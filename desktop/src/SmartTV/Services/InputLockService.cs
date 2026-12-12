using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace SmartTV.Services;

/// <summary>
/// Intercepts physical keyboard and mouse input via Win32 WH_KEYBOARD_LL and WH_MOUSE_LL hooks
/// when locked and the SmartTV window is in the foreground.
/// Injected events (LLKHF_INJECTED / LLMHF_INJECTED) are always allowed through.
/// Emergency unlock: hold ESC for 3 seconds OR press Ctrl + Shift + Alt + U.
/// </summary>
public sealed class InputLockService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const uint LLKHF_INJECTED = 0x00000010;
    private const uint LLMHF_INJECTED = 0x00000001;

    private const int VK_ESCAPE = 0x1B;
    private const int VK_CONTROL = 0x11;
    private const int VK_SHIFT = 0x10;
    private const int VK_MENU = 0x12; // Alt
    private const int VK_U = 0x55;

    private static readonly TimeSpan EmergencyEscHoldDuration = TimeSpan.FromSeconds(3);

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    // Keep delegates in private fields to prevent garbage collection while hooks are active.
    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;

    private IntPtr _keyboardHookId = IntPtr.Zero;
    private IntPtr _mouseHookId = IntPtr.Zero;
    private IntPtr _targetWindowHandle = IntPtr.Zero;
    private readonly uint _currentProcessId = (uint)Environment.ProcessId;

    private DateTime? _escHeldSinceUtc;
    private bool _isLocked;
    private bool _disposed;
    private bool _hooksInstalled;
    private bool _inHookCallback;
    private readonly SynchronizationContext? _syncContext;

    /// <summary>
    /// Raised when the input lock state changes.
    /// Parameters: (bool isLocked, string reason).
    /// </summary>
    public event Action<bool, string>? LockStateChanged;

    public bool IsLocked => _isLocked;

    public InputLockService()
    {
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
        _syncContext = SynchronizationContext.Current;
        // Hooks are installed lazily by Lock() — keeping WH_KEYBOARD_LL /
        // WH_MOUSE_LL armed while unlocked (or in tray background) routes
        // every system input event through this process for no benefit.
    }

    /// <summary>
    /// Associates the SmartTV main window handle so input is only blocked while this window is active.
    /// </summary>
    public void SetTargetWindow(IntPtr windowHandle)
    {
        _targetWindowHandle = windowHandle;
    }

    public void Lock(string reason = "Controle remoto ativo")
    {
        if (_isLocked)
            return;

        _isLocked = true;
        _escHeldSinceUtc = null;
        InstallHooks();
        LockStateChanged?.Invoke(true, reason);
    }

    public void Unlock(string reason = "Bloqueio desativado")
    {
        if (!_isLocked)
            return;

        _isLocked = false;
        _escHeldSinceUtc = null;
        ScheduleUninstallHooks();
        LockStateChanged?.Invoke(false, reason);
    }

    public void Toggle(string? reason = null)
    {
        if (_isLocked)
            Unlock(reason ?? "Bloqueio desativado");
        else
            Lock(reason ?? "Bloqueio ativado");
    }

    private void InstallHooks()
    {
        if (_hooksInstalled || _disposed) return;

        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        var moduleHandle = curModule is not null
            ? GetModuleHandle(curModule.ModuleName)
            : IntPtr.Zero;

        _keyboardHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
        _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
        _hooksInstalled = _keyboardHookId != IntPtr.Zero || _mouseHookId != IntPtr.Zero;
    }

    private void ScheduleUninstallHooks()
    {
        if (!_hooksInstalled) return;

        // Unlock can be raised from inside a hook callback itself (physical
        // input auto-unlock). Defer the unhook until the callback has
        // returned; the posted check also covers a fast re-Lock().
        if (_inHookCallback && _syncContext != null)
        {
            _syncContext.Post(_ =>
            {
                if (!_isLocked) UninstallHooks();
            }, null);
            return;
        }

        UninstallHooks();
    }

    private void UninstallHooks()
    {
        if (!_hooksInstalled) return;
        _hooksInstalled = false;

        if (_keyboardHookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHookId);
            _keyboardHookId = IntPtr.Zero;
        }

        if (_mouseHookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHookId);
            _mouseHookId = IntPtr.Zero;
        }
    }

    private bool IsTargetWindowForeground()
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return false;

        if (_targetWindowHandle != IntPtr.Zero)
            return foreground == _targetWindowHandle;

        GetWindowThreadProcessId(foreground, out var pid);
        return pid == _currentProcessId;
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        _inHookCallback = true;
        try
        {
            if (nCode >= 0 && _isLocked && IsTargetWindowForeground())
            {
                var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

                // Ignore injected (synthetic/remote) keyboard events.
                if ((hookStruct.flags & LLKHF_INJECTED) != 0)
                    return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);

                var msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    // Auto-switch back to PC mode as soon as user touches physical keyboard
                    Unlock("Modo Mouse/Teclado ativo");
                }
            }

            return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
        }
        finally
        {
            _inHookCallback = false;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        _inHookCallback = true;
        try
        {
            if (nCode >= 0 && _isLocked && IsTargetWindowForeground())
            {
                var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);

                // Ignore injected (synthetic/remote) mouse events.
                if ((hookStruct.flags & LLMHF_INJECTED) != 0)
                    return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);

                // Auto-switch back to PC mode as soon as user moves or clicks physical mouse
                Unlock("Modo Mouse/Teclado ativo");
            }

            return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
        }
        finally
        {
            _inHookCallback = false;
        }
    }

    private static bool IsEmergencyComboPressed()
    {
        return (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 &&
               (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0 &&
               (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        UninstallHooks();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
