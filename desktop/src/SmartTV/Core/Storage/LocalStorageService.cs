using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SmartTV.Core.Models;

namespace SmartTV.Core.Storage;

/// <summary>
/// Manages local persistence in %LocalAppData%\SmartTV\, including:
/// - settings.json (user preferences)
/// - identity.dat (DPAPI-encrypted TvId, PairSecret, and paired devices list)
/// - WebView2Profile directory path
/// - HMAC-SHA256 pair token generation and constant-time verification
/// </summary>
public sealed class LocalStorageService
{
    public const int MaxPairedDevices = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _sync = new();
    private readonly string _settingsPath;
    private readonly string _identityPath;
    private TvIdentityData _identity;

    public string BaseDirectory { get; }
    public string WebView2ProfilePath { get; }
    public AppSettings Settings { get; private set; }

    public string TvId
    {
        get
        {
            lock (_sync)
                return _identity.TvId;
        }
    }

    public LocalStorageService()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        BaseDirectory = Path.Combine(localAppData, "SmartTV");
        WebView2ProfilePath = Path.Combine(BaseDirectory, "WebView2Profile");
        _settingsPath = Path.Combine(BaseDirectory, "settings.json");
        _identityPath = Path.Combine(BaseDirectory, "identity.dat");

        Directory.CreateDirectory(BaseDirectory);
        Directory.CreateDirectory(WebView2ProfilePath);

        Settings = LoadSettingsInternal();
        _identity = LoadOrCreateIdentityInternal();
    }

    public void SaveSettings(AppSettings? settings = null)
    {
        lock (_sync)
        {
            if (settings is not null)
                Settings = settings;

            var json = JsonSerializer.Serialize(Settings, JsonOptions);
            File.WriteAllText(_settingsPath, json, Encoding.UTF8);
        }
    }

    public IReadOnlyList<PairedDevice> GetPairedDevices()
    {
        lock (_sync)
        {
            return _identity.PairedDevices
                .Select(d => new PairedDevice
                {
                    PhoneId = d.PhoneId,
                    DeviceName = d.DeviceName,
                    PairedAtUtc = d.PairedAtUtc,
                    LastSeenUtc = d.LastSeenUtc
                })
                .ToList();
        }
    }

    public bool CanAddPairedDevice(string phoneId)
    {
        if (string.IsNullOrWhiteSpace(phoneId))
            return false;

        lock (_sync)
        {
            if (_identity.PairedDevices.Any(d => string.Equals(d.PhoneId, phoneId.Trim(), StringComparison.Ordinal)))
                return true;

            return _identity.PairedDevices.Count < MaxPairedDevices;
        }
    }

    public PairedDevice AddOrUpdatePairedDevice(string phoneId, string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(phoneId))
            throw new ArgumentException("PhoneId cannot be empty.", nameof(phoneId));

        var trimmedId = phoneId.Trim();

        lock (_sync)
        {
            var now = DateTime.UtcNow;
            var existing = _identity.PairedDevices.FirstOrDefault(
                d => string.Equals(d.PhoneId, trimmedId, StringComparison.Ordinal));

            if (existing is not null)
            {
                if (!string.IsNullOrWhiteSpace(deviceName))
                    existing.DeviceName = deviceName.Trim();
                existing.LastSeenUtc = now;
                SaveIdentityInternal(_identity);
                return existing;
            }

            if (_identity.PairedDevices.Count >= MaxPairedDevices)
            {
                throw new InvalidOperationException(
                    $"Limite máximo de {MaxPairedDevices} aparelhos conectados atingido.");
            }

            var created = new PairedDevice
            {
                PhoneId = trimmedId,
                DeviceName = string.IsNullOrWhiteSpace(deviceName) ? "Celular" : deviceName.Trim(),
                PairedAtUtc = now,
                LastSeenUtc = now
            };

            _identity.PairedDevices.Add(created);
            SaveIdentityInternal(_identity);
            return created;
        }
    }

    public bool RemovePairedDevice(string phoneId)
    {
        if (string.IsNullOrWhiteSpace(phoneId))
            return false;

        lock (_sync)
        {
            var removed = _identity.PairedDevices.RemoveAll(
                d => string.Equals(d.PhoneId, phoneId, StringComparison.Ordinal)) > 0;

            if (removed)
                SaveIdentityInternal(_identity);

            return removed;
        }
    }

    public void ClearPairedDevices()
    {
        lock (_sync)
        {
            _identity.PairedDevices.Clear();
            SaveIdentityInternal(_identity);
        }
    }

    /// <summary>
    /// Computes the deterministic HMAC-SHA256 pair token for a given phoneId using this TV's secret.
    /// </summary>
    public string ComputePairToken(string phoneId)
    {
        if (string.IsNullOrWhiteSpace(phoneId))
            throw new ArgumentException("PhoneId cannot be empty.", nameof(phoneId));

        lock (_sync)
        {
            var key = Convert.FromBase64String(_identity.PairSecret);
            var payload = Encoding.UTF8.GetBytes($"{_identity.TvId}:{phoneId.Trim()}");
            var hash = HMACSHA256.HashData(key, payload);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
    }

    /// <summary>
    /// Verifies that the phoneId is currently paired and that the provided token matches
    /// the expected HMAC-SHA256 token using constant-time comparison.
    /// </summary>
    public bool VerifyPairToken(string phoneId, string? token)
    {
        if (string.IsNullOrWhiteSpace(phoneId) || string.IsNullOrWhiteSpace(token))
            return false;

        lock (_sync)
        {
            var isPaired = _identity.PairedDevices.Any(
                d => string.Equals(d.PhoneId, phoneId, StringComparison.Ordinal));

            if (!isPaired)
                return false;

            var expected = ComputePairToken(phoneId);
            var expectedBytes = Encoding.UTF8.GetBytes(expected);
            var providedBytes = Encoding.UTF8.GetBytes(token.Trim().ToLowerInvariant());

            if (expectedBytes.Length != providedBytes.Length)
                return false;

            return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
        }
    }

    private AppSettings LoadSettingsInternal()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.RelayUrl = "wss://smarttv-t25i.onrender.com";
                    loaded.RemoteWebBaseUrl = "https://smartvv.vercel.app";
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to default settings if file is corrupted or unreadable.
        }

        var defaults = new AppSettings();
        try
        {
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(defaults, JsonOptions), Encoding.UTF8);
        }
        catch
        {
            // Ignore write errors during initial bootstrap.
        }

        return defaults;
    }

    private TvIdentityData LoadOrCreateIdentityInternal()
    {
        try
        {
            if (File.Exists(_identityPath))
            {
                var encrypted = File.ReadAllBytes(_identityPath);
                var plainBytes = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                var json = Encoding.UTF8.GetString(plainBytes);
                var loaded = JsonSerializer.Deserialize<TvIdentityData>(json, JsonOptions);
                if (loaded is not null &&
                    !string.IsNullOrWhiteSpace(loaded.TvId) &&
                    !string.IsNullOrWhiteSpace(loaded.PairSecret))
                {
                    loaded.PairedDevices ??= new List<PairedDevice>();
                    return loaded;
                }
            }
        }
        catch
        {
            // If DPAPI decryption fails or file is corrupted, regenerate identity.
        }

        var secretBytes = RandomNumberGenerator.GetBytes(32);
        var created = new TvIdentityData
        {
            TvId = Guid.NewGuid().ToString("D"),
            PairSecret = Convert.ToBase64String(secretBytes),
            PairedDevices = new List<PairedDevice>()
        };

        SaveIdentityInternal(created);
        return created;
    }

    private void SaveIdentityInternal(TvIdentityData data)
    {
        var json = JsonSerializer.Serialize(data, JsonOptions);
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var encrypted = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(_identityPath, encrypted);
    }

    private sealed class TvIdentityData
    {
        public string TvId { get; set; } = string.Empty;
        public string PairSecret { get; set; } = string.Empty;
        public List<PairedDevice> PairedDevices { get; set; } = new();
    }
}
