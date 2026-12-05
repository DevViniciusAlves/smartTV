using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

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
        InstallHooks();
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
        LockStateChanged?.Invoke(true, reason);
    }

    public void Unlock(string reason = "Bloqueio desativado")
    {
        if (!_isLocked)
            return;

        _isLocked = false;
        _escHeldSinceUtc = null;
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
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        var moduleHandle = curModule is not null
            ? GetModuleHandle(curModule.ModuleName)
            : IntPtr.Zero;

        _keyboardHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
        _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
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
        if (nCode >= 0 && _isLocked && IsTargetWindowForeground())
        {
            var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

            // Always allow injected (synthetic/remote) keyboard events through.
            if ((hookStruct.flags & LLKHF_INJECTED) != 0)
                return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);

            var msg = wParam.ToInt32();
            var isKeyDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            var isKeyUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;

            // Emergency shortcut 1: Hold ESC for 3 seconds
            if (hookStruct.vkCode == VK_ESCAPE)
            {
                if (isKeyDown)
                {
                    _escHeldSinceUtc ??= DateTime.UtcNow;
                    if (DateTime.UtcNow - _escHeldSinceUtc.Value >= EmergencyEscHoldDuration)
                    {
                        Unlock("Atalho de emergência");
                        return (IntPtr)1;
                    }
                }
                else if (isKeyUp)
                {
                    _escHeldSinceUtc = null;
                }
            }

            // Emergency shortcut 2: Ctrl + Shift + Alt + U
            if (isKeyDown && hookStruct.vkCode == VK_U && IsEmergencyComboPressed())
            {
                Unlock("Atalho de emergência");
                return (IntPtr)1;
            }

            // Block physical keyboard event
            return (IntPtr)1;
        }

        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _isLocked && IsTargetWindowForeground())
        {
            var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);

            // Always allow injected (synthetic/remote) mouse events through.
            if ((hookStruct.flags & LLMHF_INJECTED) != 0)
                return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);

            // Block physical mouse event
            return (IntPtr)1;
        }

        return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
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
