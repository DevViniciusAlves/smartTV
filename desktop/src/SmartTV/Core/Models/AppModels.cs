using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmartTV.Core.Models;

/// <summary>
/// Connection lifecycle state between the Desktop TV app and the WebSocket relay server.
/// </summary>
public enum ConnectionStatus
{
    Disconnected,
    Connecting,
    Reconnecting,
    WakingServer,
    Connected
}

/// <summary>
/// Real-time state snapshot broadcast from the Desktop TV app to connected phone remotes.
/// Property names align with shared/protocol.json.
/// </summary>
public sealed class TvStateSnapshot
{
    [JsonPropertyName("volume")]
    public int Volume { get; set; }

    /// <summary>
    /// Screen brightness 0–100 as applied by the desktop (real monitor
    /// brightness via DDC/CI, or the equivalent dim-overlay level).
    /// </summary>
    [JsonPropertyName("brightness")]
    public int Brightness { get; set; } = 100;

    /// <summary>Active displays with their own brightness levels (phone picker).</summary>
    [JsonPropertyName("monitors")]
    public List<MonitorStateSnapshot> Monitors { get; set; } = new();

    [JsonPropertyName("selectedMonitorIndex")]
    public int SelectedMonitorIndex { get; set; }

    [JsonPropertyName("muted")]
    public bool Muted { get; set; }

    [JsonPropertyName("activeStream")]
    public string? ActiveStream { get; set; }

    [JsonPropertyName("currentView")]
    public string CurrentView { get; set; } = "home";

    [JsonPropertyName("inputLocked")]
    public bool InputLocked { get; set; }

    [JsonPropertyName("tvName")]
    public string TvName { get; set; } = Environment.MachineName;

    [JsonPropertyName("appVersion")]
    public string AppVersion { get; set; } = "1.0.0";

    /// <summary>
    /// MAC address of the primary wired network adapter, reported so the
    /// relay can build Wake-on-LAN magic packets while the PC is offline.
    /// </summary>
    [JsonPropertyName("macAddress")]
    public string MacAddress { get; set; } = GetPrimaryMacAddress();

    [JsonPropertyName("shutdownTimerMinutes")]
    public int ShutdownTimerMinutes { get; set; } = 15;

    /// <summary>
    /// Best-effort indicator that a streaming player video is currently active.
    /// Used by the remote to enable context actions like Episodes.
    /// </summary>
    [JsonPropertyName("playerActive")]
    public bool PlayerActive { get; set; }

    private static string GetPrimaryMacAddress()
    {
        try
        {
            var adapters = NetworkInterface.GetAllNetworkInterfaces()
                .Where(nic =>
                    nic.OperationalStatus == OperationalStatus.Up &&
                    nic.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    nic.GetPhysicalAddress().GetAddressBytes().Length == 6)
                .OrderByDescending(nic => nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                .ThenByDescending(nic => nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                .ToList();

            var adapter = adapters.FirstOrDefault();
            if (adapter is null)
            {
                return string.Empty;
            }

            var bytes = adapter.GetPhysicalAddress().GetAddressBytes();
            return string.Join(":", bytes.Select(b => b.ToString("X2")));
        }
        catch
        {
            return string.Empty;
        }
    }
}

/// <summary>
/// Represents a mobile device permanently paired with this SmartTV instance.
/// </summary>
public sealed class PairedDevice
{
    public string PhoneId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = "Celular";
    public DateTime PairedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>One display inside <see cref="TvStateSnapshot"/> (index, name, level).</summary>
public sealed class MonitorStateSnapshot
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("isPrimary")]
    public bool IsPrimary { get; set; }

    [JsonPropertyName("brightness")]
    public int Brightness { get; set; } = 100;
}

/// <summary>
/// User-configurable application settings persisted to %LocalAppData%\SmartTV\settings.json.
/// </summary>
public sealed class AppSettings
{
    public string RelayUrl { get; set; } = "wss://smarttv-t25i.onrender.com";
    public string RemoteWebBaseUrl { get; set; } = "https://smartvv.vercel.app";
    public bool AutoLockInputOnRemote { get; set; } = true;
    public int VolumeStep { get; set; } = 5;
    public int Brightness { get; set; } = 100;
    /// <summary>Per-monitor brightness levels by monitor index (enumeration order).</summary>
    public System.Collections.Generic.Dictionary<int, int> MonitorBrightness { get; set; } = new();
    public bool StartWithWindows { get; set; } = true;
    public int MonitorIndex { get; set; } = 0;
    public bool AutoCheckUpdates { get; set; } = true;
    public string TvName { get; set; } = Environment.MachineName;
    public string? SavedPairCode { get; set; }
    public int ShutdownTimerMinutes { get; set; } = 15;
}

/// <summary>
/// Event payload dispatched when an authenticated phone sends a REMOTE_CMD action.
/// </summary>
public sealed class RemoteCommandEventArgs : EventArgs
{
    public string PhoneId { get; }
    public string Action { get; }
    public JsonElement? Payload { get; }

    public RemoteCommandEventArgs(string phoneId, string action, JsonElement? payload)
    {
        PhoneId = phoneId;
        Action = action;
        Payload = payload;
    }

    public string? GetPayloadString(string propertyName)
    {
        if (Payload is { ValueKind: JsonValueKind.Object } obj &&
            obj.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    public int? GetPayloadInt(string propertyName)
    {
        if (Payload is { ValueKind: JsonValueKind.Object } obj &&
            obj.TryGetProperty(propertyName, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val))
                return val;
        }

        return null;
    }

    public double? GetPayloadDouble(string propertyName)
    {
        if (Payload is { ValueKind: JsonValueKind.Object } obj &&
            obj.TryGetProperty(propertyName, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var val))
                return val;
        }

        return null;
    }
}
