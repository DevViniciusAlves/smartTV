using System;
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

/// <summary>
/// User-configurable application settings persisted to %LocalAppData%\SmartTV\settings.json.
/// </summary>
public sealed class AppSettings
{
    public string RelayUrl { get; set; } = "wss://smarttv-relay.onrender.com/ws";
    public string RemoteWebBaseUrl { get; set; } = "https://smarttv-relay.onrender.com";
    public bool AutoLockInputOnRemote { get; set; } = true;
    public int VolumeStep { get; set; } = 5;
    public bool StartWithWindows { get; set; } = false;
    public int MonitorIndex { get; set; } = 0;
    public bool AutoCheckUpdates { get; set; } = true;
    public string TvName { get; set; } = Environment.MachineName;
    public string? SavedPairCode { get; set; }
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
