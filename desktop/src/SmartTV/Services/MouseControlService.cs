using System;
using System.Runtime.InteropServices;

namespace SmartTV.Services;

/// <summary>
/// Moves and clicks the real OS cursor via SendInput (relative motion).
/// Injected events carry LLMHF_INJECTED, so InputLockService lets them
/// through without auto-unlocking the physical keyboard/mouse lock.
/// </summary>
public static class MouseControlService
{
    private const int INPUT_MOUSE = 0;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;

    public static void MoveRelative(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        var input = MouseInput(dx, dy, MOUSEEVENTF_MOVE);
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    public static void Click(string? button)
    {
        bool right = string.Equals(button, "right", StringComparison.OrdinalIgnoreCase);
        uint down = right ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN;
        uint up = right ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP;
        var inputs = new[] { MouseInput(0, 0, down), MouseInput(0, 0, up) };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT MouseInput(int dx, int dy, uint flags) => new()
    {
        type = INPUT_MOUSE,
        U = new InputUnion
        {
            mi = new MOUSEINPUT
            {
                dx = dx,
                dy = dy,
                mouseData = 0,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = IntPtr.Zero
            }
        }
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint cInputs, INPUT[] pInputs, int cbSize);
}
