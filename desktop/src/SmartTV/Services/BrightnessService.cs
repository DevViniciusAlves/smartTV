using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SmartTV.Services;

/// <summary>Bounds of a display in DIPs (ready for WPF window positioning).</summary>
public readonly struct DisplayBoundsDip
{
    public DisplayBoundsDip(double x, double y, double width, double height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
}

/// <summary>One active display as seen by the brightness feature.</summary>
public sealed class MonitorBrightnessInfo
{
    public int Index { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsPrimary { get; set; }
    public DisplayBoundsDip Bounds { get; set; }
}

/// <summary>
/// Per-monitor screen brightness (0–100).
///
/// For each display it first tries the real panel brightness via DDC/CI
/// (dxva2.dll) and *verifies* by reading the value back — some monitors/TVs
/// accept the command but silently ignore it. When a display does not
/// support DDC/CI (common on TVs, e.g. "Generic PnP Monitor" returns
/// ERROR_GEN_FAILURE), that monitor falls back to a dim overlay window
/// covering only that screen (<see cref="IsMonitorUsingOverlay"/>), which
/// always works. Each monitor keeps its own level; the phone selects which
/// monitor the slider edits.
/// </summary>
public sealed class BrightnessService
{
    private static readonly TimeSpan HardwareReprobeDelay = TimeSpan.FromSeconds(30);
    private const uint MONITORINFOF_PRIMARY = 0x1;

    private readonly object _sync = new();
    private readonly List<IntPtr> _hMonitors = new();
    private readonly List<MonitorBrightnessInfo> _monitors = new();
    private readonly List<int> _brightnessByMonitor = new();
    private readonly List<bool> _hardwareWorks = new();
    private readonly List<bool> _usingOverlay = new();
    private readonly List<DateTime> _lastHardwareProbeUtc = new();
    private int _selectedMonitorIndex;

    /// <summary>
    /// Raised when a monitor's brightness is (re)applied.
    /// Parameters: (int monitorIndex, int brightness 0-100, bool usingOverlayFallback).
    /// </summary>
    public event Action<int, int, bool>? BrightnessChanged;

    /// <summary>Raised when the display list or the selected monitor changes.</summary>
    public event Action? MonitorsChanged;

    /// <summary>Active displays, in enumeration order (index = monitorIndex).</summary>
    public IReadOnlyList<MonitorBrightnessInfo> Monitors
    {
        get
        {
            lock (_sync)
                return _monitors.ToList();
        }
    }

    public int SelectedMonitorIndex
    {
        get
        {
            lock (_sync)
                return _selectedMonitorIndex;
        }
    }

    /// <summary>Brightness (0–100) of the currently selected monitor.</summary>
    public int Brightness => GetMonitorBrightness(SelectedMonitorIndex);

    /// <summary>True when the selected monitor needs the dim overlay.</summary>
    public bool UsingOverlayFallback => IsMonitorUsingOverlay(SelectedMonitorIndex);

    public IReadOnlyDictionary<int, int> BrightnessByMonitor
    {
        get
        {
            lock (_sync)
            {
                var copy = new Dictionary<int, int>();
                for (int i = 0; i < _brightnessByMonitor.Count; i++)
                    copy[i] = _brightnessByMonitor[i];
                return copy;
            }
        }
    }

    /// <param name="legacyBrightness">Pre-per-monitor setting (seed for the selected monitor).</param>
    /// <param name="initialSelectedMonitorIndex">Persisted selected monitor (Settings.MonitorIndex).</param>
    /// <param name="persistedByMonitor">Persisted per-monitor levels, if any.</param>
    public BrightnessService(
        int legacyBrightness = 100,
        int initialSelectedMonitorIndex = 0,
        IReadOnlyDictionary<int, int>? persistedByMonitor = null)
    {
        _selectedMonitorIndex = Math.Max(0, initialSelectedMonitorIndex);
        _seedLegacyBrightness = Math.Clamp(legacyBrightness, 0, 100);
        if (persistedByMonitor is not null)
        {
            foreach (var kv in persistedByMonitor)
                _seedByMonitor[kv.Key] = Math.Clamp(kv.Value, 0, 100);
        }

        SystemEvents.DisplaySettingsChanged += (_, _) => RefreshMonitors();
    }

    private readonly int _seedLegacyBrightness;
    private readonly Dictionary<int, int> _seedByMonitor = new();

    public int GetMonitorBrightness(int monitorIndex)
    {
        lock (_sync)
        {
            return monitorIndex >= 0 && monitorIndex < _brightnessByMonitor.Count
                ? _brightnessByMonitor[monitorIndex]
                : 100;
        }
    }

    public bool IsMonitorUsingOverlay(int monitorIndex)
    {
        lock (_sync)
        {
            return monitorIndex >= 0 && monitorIndex < _usingOverlay.Count
                ? _usingOverlay[monitorIndex]
                : true;
        }
    }

    /// <summary>
    /// Startup sync: enumerates displays, adopts real hardware brightness
    /// where DDC/CI answers, otherwise re-applies persisted levels.
    /// Safe (and intended) to run on a background thread.
    /// </summary>
    public void Initialize()
    {
        EnumerateMonitors(out var handles, out var infos);

        lock (_sync)
        {
            ReplaceMonitorsLocked(handles, infos, keepExistingValues: false);
            _selectedMonitorIndex = Math.Clamp(_selectedMonitorIndex, 0, Math.Max(0, _monitors.Count - 1));
        }

        for (int i = 0; i < Monitors.Count; i++)
            SeedMonitorBrightness(i);

        RaiseMonitorsChanged();
        for (int i = 0; i < Monitors.Count; i++)
        {
            BrightnessChanged?.Invoke(i, GetMonitorBrightness(i), IsMonitorUsingOverlay(i));
        }
    }

    /// <summary>Re-enumerates displays (display-settings change), preserving levels by index.</summary>
    public void RefreshMonitors()
    {
        List<MonitorBrightnessInfo> infos;
        List<int> oldBrightness;
        List<bool> oldHardwareWorks;
        List<bool> oldOverlay;
        List<DateTime> oldProbed;

        lock (_sync)
        {
            oldBrightness = new List<int>(_brightnessByMonitor);
            oldHardwareWorks = new List<bool>(_hardwareWorks);
            oldOverlay = new List<bool>(_usingOverlay);
            oldProbed = new List<DateTime>(_lastHardwareProbeUtc);
        }

        EnumerateMonitors(out var handles, out infos);

        lock (_sync)
        {
            ReplaceMonitorsLocked(handles, infos, keepExistingValues: false);
            for (int i = 0; i < _monitors.Count; i++)
            {
                if (i < oldBrightness.Count)
                {
                    _brightnessByMonitor[i] = oldBrightness[i];
                    _hardwareWorks[i] = oldHardwareWorks[i];
                    _usingOverlay[i] = oldOverlay[i];
                    _lastHardwareProbeUtc[i] = oldProbed[i];
                }
            }
            _selectedMonitorIndex = Math.Clamp(_selectedMonitorIndex, 0, Math.Max(0, _monitors.Count - 1));
        }

        // Brand-new displays (index beyond the previous list) get seeded.
        for (int i = oldBrightness.Count; i < Monitors.Count; i++)
            SeedMonitorBrightness(i);

        RaiseMonitorsChanged();
        for (int i = 0; i < Monitors.Count; i++)
        {
            BrightnessChanged?.Invoke(i, GetMonitorBrightness(i), IsMonitorUsingOverlay(i));
        }
    }

    /// <summary>Selects which monitor the phone slider edits (no level change).</summary>
    public void SelectMonitor(int monitorIndex)
    {
        bool changed;
        lock (_sync)
        {
            int clamped = _monitors.Count == 0
                ? 0
                : Math.Clamp(monitorIndex, 0, _monitors.Count - 1);
            changed = clamped != _selectedMonitorIndex;
            _selectedMonitorIndex = clamped;
        }

        if (changed)
            RaiseMonitorsChanged();
    }

    public void SetBrightness(int brightness) => SetBrightness(SelectedMonitorIndex, brightness);

    /// <summary>
    /// Applies a new brightness to one monitor: real panel brightness when
    /// DDC/CI verifiably works there, otherwise the per-monitor dim overlay.
    /// </summary>
    public void SetBrightness(int monitorIndex, int brightness)
    {
        var clamped = Math.Clamp(brightness, 0, 100);

        int index;
        lock (_sync)
        {
            if (_monitors.Count == 0 || monitorIndex < 0 || monitorIndex >= _monitors.Count)
                index = _selectedMonitorIndex;
            else
                index = monitorIndex;

            if (index >= _brightnessByMonitor.Count)
            {
                BrightnessChanged?.Invoke(index, clamped, true);
                return;
            }

            _brightnessByMonitor[index] = clamped;
        }

        bool shouldProbe;
        lock (_sync)
        {
            shouldProbe = _hardwareWorks[index]
                || DateTime.UtcNow - _lastHardwareProbeUtc[index] >= HardwareReprobeDelay;
        }

        bool appliedViaHardware = false;
        if (shouldProbe)
        {
            appliedViaHardware = TrySetHardwareBrightness(index, clamped);
            lock (_sync)
            {
                _hardwareWorks[index] = appliedViaHardware;
                _lastHardwareProbeUtc[index] = DateTime.UtcNow;
            }
        }

        bool overlay;
        lock (_sync)
        {
            _usingOverlay[index] = !appliedViaHardware;
            overlay = _usingOverlay[index];
        }

        BrightnessChanged?.Invoke(index, clamped, overlay);
    }

    // ------------------------------------------------------------------
    // Seeding
    // ------------------------------------------------------------------

    private void SeedMonitorBrightness(int index)
    {
        if (TryGetHardwareBrightness(index, out int hardwareBrightness))
        {
            lock (_sync)
            {
                _brightnessByMonitor[index] = hardwareBrightness;
                _hardwareWorks[index] = true;
                _usingOverlay[index] = false;
                _lastHardwareProbeUtc[index] = DateTime.UtcNow;
            }
            return;
        }

        int requested = InitialSeedFor(index);
        bool appliedViaHardware = false;

        lock (_sync)
        {
            _brightnessByMonitor[index] = requested;
            _lastHardwareProbeUtc[index] = DateTime.UtcNow;
        }

        if (requested != 100)
            appliedViaHardware = TrySetHardwareBrightness(index, requested);

        lock (_sync)
        {
            _hardwareWorks[index] = appliedViaHardware;
            _usingOverlay[index] = !appliedViaHardware;
        }
    }

    private int InitialSeedFor(int index)
    {
        lock (_sync)
        {
            if (_seedByMonitor.TryGetValue(index, out int persisted))
                return persisted;
            return index == _selectedMonitorIndex ? _seedLegacyBrightness : 100;
        }
    }

    private void RaiseMonitorsChanged()
    {
        try
        {
            MonitorsChanged?.Invoke();
        }
        catch
        {
            // A faulty subscriber must never break monitor refresh.
        }
    }

    // Must be called with _sync held.
    private void ReplaceMonitorsLocked(List<IntPtr> handles, List<MonitorBrightnessInfo> infos, bool keepExistingValues)
    {
        _hMonitors.Clear();
        _hMonitors.AddRange(handles);
        _monitors.Clear();
        _monitors.AddRange(infos);

        if (!keepExistingValues)
        {
            _brightnessByMonitor.Clear();
            _hardwareWorks.Clear();
            _usingOverlay.Clear();
            _lastHardwareProbeUtc.Clear();
            for (int i = 0; i < infos.Count; i++)
            {
                _brightnessByMonitor.Add(InitialSeedFor(i));
                _hardwareWorks.Add(false);
                _usingOverlay.Add(true);
                _lastHardwareProbeUtc.Add(DateTime.MinValue);
            }
        }
    }

    // ------------------------------------------------------------------
    // Display enumeration (names, primary flag, DIP bounds)
    // ------------------------------------------------------------------

    private static void EnumerateMonitors(out List<IntPtr> handles, out List<MonitorBrightnessInfo> infos)
    {
        var collected = new List<IntPtr>();
        infos = new List<MonitorBrightnessInfo>();

        try
        {
            MonitorEnumProc callback = (hMonitor, _, _, _) =>
            {
                collected.Add(hMonitor);
                return true;
            };

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        }
        catch
        {
            // Enumeration failed; caller falls back to a synthetic entry below.
        }

        for (int i = 0; i < collected.Count; i++)
            infos.Add(BuildMonitorInfo(i, collected[i]));

        if (infos.Count == 0)
        {
            infos.Add(new MonitorBrightnessInfo
            {
                Index = 0,
                Name = "Monitor principal",
                IsPrimary = true,
                Bounds = new DisplayBoundsDip(0, 0, 1920, 1080),
            });
            collected.Add(IntPtr.Zero);
        }

        handles = collected;
    }

    private static MonitorBrightnessInfo BuildMonitorInfo(int index, IntPtr hMonitor)
    {
        string deviceName = string.Empty;
        bool isPrimary = index == 0;
        var bounds = new DisplayBoundsDip(0, 0, 1920, 1080);

        if (hMonitor != IntPtr.Zero)
        {
            try
            {
                var info = new MONITORINFOEXW { cbSize = Marshal.SizeOf<MONITORINFOEXW>() };
                if (GetMonitorInfoW(hMonitor, ref info))
                {
                    deviceName = info.szDevice ?? string.Empty;
                    isPrimary = (info.dwFlags & MONITORINFOF_PRIMARY) != 0;

                    double scale = 1.0;
                    try
                    {
                        if (GetDpiForMonitor(hMonitor, 0, out uint dpiX, out uint dpiY) == 0 && dpiX > 0)
                            scale = dpiX / 96.0;
                        _ = dpiY;
                    }
                    catch { }

                    bounds = new DisplayBoundsDip(
                        info.rcMonitor.Left / scale,
                        info.rcMonitor.Top / scale,
                        (info.rcMonitor.Right - info.rcMonitor.Left) / scale,
                        (info.rcMonitor.Bottom - info.rcMonitor.Top) / scale);
                }
            }
            catch { }
        }

        string? physicalDescription = GetPhysicalDescription(hMonitor);
        string name = !string.IsNullOrWhiteSpace(physicalDescription)
            ? (string.IsNullOrWhiteSpace(deviceName) ? physicalDescription! : $"{deviceName} · {physicalDescription}")
            : (!string.IsNullOrWhiteSpace(deviceName) ? deviceName : $"Monitor {index + 1}");

        return new MonitorBrightnessInfo
        {
            Index = index,
            Name = name,
            IsPrimary = isPrimary,
            Bounds = bounds,
        };
    }

    private static string? GetPhysicalDescription(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero)
            return null;

        try
        {
            var monitors = new PHYSICAL_MONITOR[1];
            if (GetPhysicalMonitorsFromHMONITOR(hMonitor, 1, monitors)
                && monitors[0].hPhysicalMonitor != IntPtr.Zero)
            {
                string? description = monitors[0].szPhysicalMonitorDescription;
                DestroyPhysicalHandles(new List<IntPtr> { monitors[0].hPhysicalMonitor });
                return description;
            }
        }
        catch
        {
            // No physical monitor/DESC; caller falls back to the device name.
        }

        return null;
    }

    // ------------------------------------------------------------------
    // DDC/CI hardware path (dxva2.dll), per monitor
    // ------------------------------------------------------------------

    private bool TryGetHardwareBrightness(int monitorIndex, out int brightnessPercent)
    {
        brightnessPercent = 100;
        IntPtr hMonitor = GetHMonitor(monitorIndex);
        if (hMonitor == IntPtr.Zero)
            return false;

        var handles = GetPhysicalHandles(hMonitor);
        try
        {
            foreach (var handle in handles)
            {
                if (GetMonitorBrightness(handle, out uint min, out uint current, out uint max)
                    && max > min)
                {
                    brightnessPercent = (int)Math.Round((current - min) * 100.0 / (max - min));
                    brightnessPercent = Math.Clamp(brightnessPercent, 0, 100);
                    return true;
                }
            }
            return false;
        }
        finally
        {
            DestroyPhysicalHandles(handles);
        }
    }

    private bool TrySetHardwareBrightness(int monitorIndex, int brightnessPercent)
    {
        IntPtr hMonitor = GetHMonitor(monitorIndex);
        if (hMonitor == IntPtr.Zero)
            return false;

        var handles = GetPhysicalHandles(hMonitor);
        try
        {
            bool anyVerified = false;

            foreach (var handle in handles)
            {
                if (!GetMonitorBrightness(handle, out uint min, out _, out uint max) || max <= min)
                    continue;

                uint target = (uint)Math.Round(min + (max - min) * brightnessPercent / 100.0);
                target = Math.Clamp(target, min, max);

                if (!SetMonitorBrightness(handle, target))
                    continue;

                // Verify by reading back: some monitors/TVs return success
                // from Set but silently ignore the value. Trusting that
                // would suppress the overlay fallback and show no change.
                if (GetMonitorBrightness(handle, out _, out uint readback, out _))
                {
                    uint tolerance = Math.Max(1u, (max - min) / 50u);
                    uint diff = readback >= target ? readback - target : target - readback;
                    if (diff <= tolerance)
                        anyVerified = true;
                }
            }

            return anyVerified;
        }
        finally
        {
            DestroyPhysicalHandles(handles);
        }
    }

    private IntPtr GetHMonitor(int monitorIndex)
    {
        lock (_sync)
        {
            return monitorIndex >= 0 && monitorIndex < _hMonitors.Count
                ? _hMonitors[monitorIndex]
                : IntPtr.Zero;
        }
    }

    private static List<IntPtr> GetPhysicalHandles(IntPtr hMonitor)
    {
        var result = new List<IntPtr>();

        if (hMonitor == IntPtr.Zero)
            return result;

        try
        {
            var monitors = new PHYSICAL_MONITOR[1];
            if (GetPhysicalMonitorsFromHMONITOR(hMonitor, 1, monitors)
                && monitors[0].hPhysicalMonitor != IntPtr.Zero)
            {
                result.Add(monitors[0].hPhysicalMonitor);
            }
        }
        catch
        {
            // Monitor does not expose physical handles (no DDC/CI); skip it.
        }

        return result;
    }

    private static void DestroyPhysicalHandles(List<IntPtr> handles)
    {
        if (handles.Count == 0)
            return;

        try
        {
            DestroyPhysicalMonitors((uint)handles.Count,
                handles.ConvertAll(h => new PHYSICAL_MONITOR
                {
                    hPhysicalMonitor = h,
                    szPhysicalMonitorDescription = string.Empty,
                }).ToArray());
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    // Third parameter is the RECT* clip rectangle; unused, so IntPtr avoids
    // ref-parameter marshaling problems on the P/Invoke signature.
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

    // Native PHYSICAL_MONITOR holds a WCHAR[128] description, so the managed
    // layout must be Unicode (Auto): 264 bytes. CharSet.Ansi marshals only
    // 136 bytes — the native call overflows the buffer and the handle copy
    // back comes out wrong (verified empirically: handle 0 / garbled text).
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFOEXW
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    // EnumDisplayMonitors lives in user32.dll, NOT dxva2.dll (importing it
    // from dxva2 throws EntryPointNotFoundException on first call).
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEXW lpmi);

    [DllImport("shcore.dll", SetLastError = true)]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinBrightness, out uint pdwCurrentBrightness, out uint pdwMaxBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);
}
