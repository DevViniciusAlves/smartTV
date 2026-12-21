using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SmartTV.Views;

/// <summary>
/// Per-monitor dim layer used when that display does not accept real
/// brightness control via DDC/CI. One instance per display, covering only
/// that screen; stays click-through (WS_EX_TRANSPARENT), never takes
/// focus/activation, and only exists while a dim level is active —
/// closing the app removes it (brightness restored).
/// </summary>
public partial class BrightnessDimWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    public BrightnessDimWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => MakeClickThrough();
    }

    /// <summary>
    /// Applies this monitor's dim level (0–100) over the given DIP bounds.
    /// No-ops (and hides) at 100 or when real hardware brightness is in effect.
    /// One window instance exists per display; each keeps its own level.
    /// </summary>
    public void Apply(Rect bounds, int brightness, bool usingOverlayFallback)
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                int clamped = Math.Clamp(brightness, 0, 100);
                double dim = usingOverlayFallback ? (100 - clamped) / 100.0 * 0.85 : 0;

                if (dim <= 0.001 || bounds.Width <= 0 || bounds.Height <= 0)
                {
                    if (IsVisible)
                        Hide();
                    Opacity = 0;
                    return;
                }

                Left = bounds.X;
                Top = bounds.Y;
                Width = bounds.Width;
                Height = bounds.Height;

                if (!IsVisible)
                    Show();

                Opacity = dim;
            }
            catch { }
        });
    }

    private void MakeClickThrough()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
                return;

            IntPtr exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            IntPtr newStyle = new IntPtr(exStyle.ToInt64() | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, newStyle);
        }
        catch { }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
