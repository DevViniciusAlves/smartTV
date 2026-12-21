using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace SmartTV.Services;

/// <summary>
/// Hard-locks physical keyboard and mouse while the phone remote is in use
/// (WH_KEYBOARD_LL / WH_MOUSE_LL): while locked and SmartTV is foreground,
/// physical events are swallowed (return 1) so they neither move the cursor
/// nor reach the app. The first physical touch hands control back to the PC
/// (Unlock) but that triggering event is still swallowed — it never leaks
/// into the app. Injected events (phone touchpad via SendInput,
/// LLKHF_INJECTED / LLMHF_INJECTED) always pass through.
/// </summary>
public sealed class InputLockService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;

    private const uint LLKHF_INJECTED = 0x00000010;
    private const uint LLMHF_INJECTED = 0x00000001;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    // Keep delegates in private fields to prevent garbage collection while hooks are active.
    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;

    private IntPtr _keyboardHookId = IntPtr.Zero;
    private IntPtr _mouseHookId = IntPtr.Zero;
    private IntPtr _targetWindowHandle = IntPtr.Zero;
    private readonly uint _currentProcessId = (uint)Environment.ProcessId;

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
        InstallHooks();
        LockStateChanged?.Invoke(true, reason);
    }

    public void Unlock(string reason = "Bloqueio desativado")
    {
        if (!_isLocked)
            return;

        _isLocked = false;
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

                // Injected (synthetic/remote) keyboard events always pass.
                if ((hookStruct.flags & LLKHF_INJECTED) != 0)
                    return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);

                // Physical keyboard is dead while locked. The first touch
                // hands control back to PC mode (any key/message), but the
                // triggering event itself is swallowed so it never leaks
                // into the app (no stray typing from the takeover press).
                Unlock("Modo Mouse/Teclado ativo");
                return (IntPtr)1;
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

                // Injected (phone touchpad via SendInput) mouse events always pass.
                if ((hookStruct.flags & LLMHF_INJECTED) != 0)
                    return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);

                // Physical mouse is dead while locked: swallow the event so
                // the cursor doesn't jump/move, and hand control back to PC
                // mode. The next physical events flow normally (hooks are
                // uninstalled right after this callback returns).
                Unlock("Modo Mouse/Teclado ativo");
                return (IntPtr)1;
            }

            return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
        }
        finally
        {
            _inHookCallback = false;
        }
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
}
