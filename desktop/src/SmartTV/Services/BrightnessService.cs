using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SmartTV.Services;

/// <summary>
/// Controls screen brightness (0–100).
///
/// Tries the real monitor brightness first via DDC/CI (dxva2.dll — works on
/// most external monitors/TVs that expose it, and on some internal panels).
/// When no monitor responds, falls back to a dim overlay over the SmartTV
/// window (<see cref="UsingOverlayFallback"/>), which always works but only
/// darkens the app surface, not the whole desktop.
///
/// Slow DDC/CI failures are cached: after a failed probe the hardware path
/// is only re-tried after <see cref="HardwareReprobeDelay"/>, so dragging
/// the phone slider never floods the UI thread with failing calls.
/// </summary>
public sealed class BrightnessService
{
    private static readonly TimeSpan HardwareReprobeDelay = TimeSpan.FromSeconds(30);

    private readonly object _sync = new();
    private int _brightness;
    private bool _usingOverlayFallback = true;
    private bool _hardwareWorks;
    private DateTime _lastHardwareProbeUtc = DateTime.MinValue;

    /// <summary>
    /// Raised whenever brightness is applied.
    /// Parameters: (int brightness 0-100, bool usingOverlayFallback).
    /// </summary>
    public event Action<int, bool>? BrightnessChanged;

    public int Brightness
    {
        get
        {
            lock (_sync)
                return _brightness;
        }
    }

    /// <summary>
    /// True when the last apply could not reach the monitor hardware and the
    /// dim overlay must be shown instead to make the change visible.
    /// </summary>
    public bool UsingOverlayFallback
    {
        get
        {
            lock (_sync)
                return _usingOverlayFallback;
        }
    }

    /// <param name="initialBrightness">Persisted brightness from settings (0–100).</param>
    public BrightnessService(int initialBrightness = 100)
    {
        _brightness = Math.Clamp(initialBrightness, 0, 100);
    }

    /// <summary>
    /// Startup sync: if a monitor answers DDC/CI queries, its current hardware
    /// brightness becomes the source of truth; otherwise the persisted value
    /// is re-applied. Always raises <see cref="BrightnessChanged"/> once.
    /// Safe (and intended) to run on a background thread.
    /// </summary>
    public void Initialize()
    {
        bool appliedViaHardware = false;

        if (TryGetHardwareBrightness(out int hardwareBrightness))
        {
            lock (_sync)
            {
                _brightness = hardwareBrightness;
                _hardwareWorks = true;
                _lastHardwareProbeUtc = DateTime.UtcNow;
            }
            appliedViaHardware = true;
        }
        else
        {
            lock (_sync)
                _lastHardwareProbeUtc = DateTime.UtcNow;

            int requested;
            lock (_sync)
                requested = _brightness;

            if (requested != 100)
                appliedViaHardware = TrySetHardwareBrightness(requested);
        }

        int current;
        bool overlay;
        lock (_sync)
        {
            _usingOverlayFallback = !appliedViaHardware;
            current = _brightness;
            overlay = _usingOverlayFallback;
        }

        BrightnessChanged?.Invoke(current, overlay);
    }

    /// <summary>
    /// Applies a new brightness (0–100): real monitor brightness when the
    /// hardware path works, otherwise signals the overlay fallback.
    /// </summary>
    public void SetBrightness(int brightness)
    {
        var clamped = Math.Clamp(brightness, 0, 100);

        lock (_sync)
            _brightness = clamped;

        bool shouldProbe;
        lock (_sync)
        {
            shouldProbe = _hardwareWorks
                || DateTime.UtcNow - _lastHardwareProbeUtc >= HardwareReprobeDelay;
        }

        bool appliedViaHardware = false;
        if (shouldProbe)
        {
            appliedViaHardware = TrySetHardwareBrightness(clamped);
            lock (_sync)
            {
                _hardwareWorks = appliedViaHardware;
                _lastHardwareProbeUtc = DateTime.UtcNow;
            }
        }

        bool overlay;
        lock (_sync)
        {
            _usingOverlayFallback = !appliedViaHardware;
            overlay = _usingOverlayFallback;
        }

        BrightnessChanged?.Invoke(clamped, overlay);
    }

    // ------------------------------------------------------------------
    // DDC/CI hardware path (dxva2.dll)
    // ------------------------------------------------------------------

    private static bool TryGetHardwareBrightness(out int brightnessPercent)
    {
        int result = 100;
        bool found = false;

        ForEachPhysicalMonitor(handle =>
        {
            if (found)
                return;

            if (GetMonitorBrightness(handle, out uint min, out uint current, out uint max)
                && max > min)
            {
                result = (int)Math.Round((current - min) * 100.0 / (max - min));
                result = Math.Clamp(result, 0, 100);
                found = true;
            }
        });

        brightnessPercent = result;
        return found;
    }

    private static bool TrySetHardwareBrightness(int brightnessPercent)
    {
        bool anyApplied = false;

        ForEachPhysicalMonitor(handle =>
        {
            if (GetMonitorBrightness(handle, out uint min, out _, out uint max)
                && max > min)
            {
                uint target = (uint)Math.Round(min + (max - min) * brightnessPercent / 100.0);
                target = Math.Clamp(target, min, max);
                if (SetMonitorBrightness(handle, target))
                    anyApplied = true;
            }
        });

        return anyApplied;
    }

    private static void ForEachPhysicalMonitor(Action<IntPtr> action)
    {
        var handles = new List<IntPtr>();

        try
        {
            MonitorEnumProc callback = (hMonitor, _, _, _) =>
            {
                // lprcMonitor (RECT*) is unused; passed as IntPtr to avoid ref marshaling.
                var monitors = new PHYSICAL_MONITOR[1];
                try
                {
                    if (GetPhysicalMonitorsFromHMONITOR(hMonitor, 1, monitors)
                        && monitors[0].hPhysicalMonitor != IntPtr.Zero)
                    {
                        handles.Add(monitors[0].hPhysicalMonitor);
                    }
                }
                catch
                {
                    // Monitor does not expose physical handles; skip it.
                }
                return true;
            };

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        }
        catch
        {
            // dxva2 unavailable / enumeration failed — caller falls back to overlay.
        }

        if (handles.Count == 0)
            return;

        try
        {
            foreach (var handle in handles)
            {
                try
                {
                    action(handle);
                }
                catch
                {
                    // Ignore individual monitor failures.
                }
            }
        }
        finally
        {
            try
            {
                DestroyPhysicalMonitors((uint)handles.Count,
                    handles.ConvertAll(h => new PHYSICAL_MONITOR
                    {
                        hPhysicalMonitor = h,
                        szPhysicalMonitorDescription = string.Empty
                    }).ToArray());
            }
            catch
            {
                // Ignore cleanup errors.
            }
        }
    }

    // Third parameter is the RECT* clip rectangle; unused, so IntPtr avoids
    // ref-parameter marshaling problems on the P/Invoke signature.
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinBrightness, out uint pdwCurrentBrightness, out uint pdwMaxBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);
}
