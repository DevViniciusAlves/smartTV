using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace SmartTV.Services;

/// <summary>
/// Metadata describing the latest published release from GitHub Releases (latest.json).
/// </summary>
public sealed class UpdateInfo
{
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("downloadUrl")]
    public string DownloadUrl { get; set; } = string.Empty;

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("releaseNotes")]
    public string ReleaseNotes { get; set; } = string.Empty;

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;

    [JsonIgnore]
    public string EffectiveReleaseNotes =>
        !string.IsNullOrWhiteSpace(ReleaseNotes) ? ReleaseNotes : Notes;

    [JsonPropertyName("publishedAt")]
    public string PublishedAt { get; set; } = string.Empty;
}

/// <summary>
/// Progress report emitted while downloading and verifying an application update.
/// </summary>
public sealed record UpdateProgress(
    long BytesReceived,
    long? TotalBytes,
    double Percentage,
    string StatusMessage);

/// <summary>
/// Checks for updates via GitHub Releases direct download (latest.json, zero API rate limit),
/// verifies SHA-256 integrity, performs safe in-place binary replacement, and cleans up old binaries.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string DefaultLatestJsonUrl =
        "https://github.com/DevViniciusAlves/smartTV/releases/latest/download/latest.json";

    public const string GitHubLatestReleaseApiUrl =
        "https://api.github.com/repos/DevViniciusAlves/smartTV/releases/latest";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly string _manifestUrl;

    public UpdateService(string? manifestUrl = null)
    {
        _manifestUrl = string.IsNullOrWhiteSpace(manifestUrl) ? DefaultLatestJsonUrl : manifestUrl;
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SmartTV", CurrentVersionString));
        _httpClient.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
    }

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);

    public static string CurrentVersionString
    {
        get
        {
            var v = CurrentVersion;
            return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    /// <summary>
    /// Checks latest.json (and falls back to GitHub Releases API if needed) and returns
    /// UpdateInfo if a newer version is available; otherwise null.
    /// Throws when neither source can be fetched or parsed.
    /// </summary>
    public async Task<UpdateInfo?> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        UpdateInfo? info = null;
        Exception? primaryError = null;

        try
        {
            info = await FetchFromManifestUrlAsync(_manifestUrl, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            primaryError = ex;
        }

        // If primary manifest failed OR returned same/older version, double-check GitHub API
        // to bypass any stale CDN redirect on releases/latest/download/latest.json.
        if (info is null || !IsRemoteNewer(info.Version))
        {
            try
            {
                var apiInfo = await FetchFromGitHubApiAsync(ct).ConfigureAwait(false);
                if (apiInfo is not null && (info is null || IsVersionGreater(apiInfo.Version, info.Version)))
                {
                    info = apiInfo;
                }
            }
            catch
            {
                // Ignore API rate-limit or transient errors if primary succeeded
            }
        }

        if (info is null)
        {
            throw primaryError ?? new InvalidOperationException("Não foi possível consultar atualizações.");
        }

        return IsRemoteNewer(info.Version) ? info : null;
    }

    private async Task<UpdateInfo> FetchFromManifestUrlAsync(string manifestUrl, CancellationToken ct)
    {
        var cacheBuster = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var url = manifestUrl.Contains('?')
            ? $"{manifestUrl}&t={cacheBuster}"
            : $"{manifestUrl}?t={cacheBuster}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };

        using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Falha ao consultar atualizações (HTTP {(int)response.StatusCode}). Verifique se o release público com latest.json está disponível.");
        }

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        UpdateInfo? info;
        try
        {
            info = JsonSerializer.Deserialize<UpdateInfo>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("Manifesto de atualização inválido (latest.json).", ex);
        }

        if (info is null || string.IsNullOrWhiteSpace(info.Version) || string.IsNullOrWhiteSpace(info.DownloadUrl))
            throw new InvalidOperationException("Manifesto de atualização incompleto (versão/download ausentes).");

        if (!TryParseNormalizedVersion(info.Version, out _))
            throw new InvalidOperationException($"Versão de atualização inválida: '{info.Version}'.");

        return info;
    }

    private async Task<UpdateInfo?> FetchFromGitHubApiAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, GitHubLatestReleaseApiUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };

        using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return null;

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var tagName = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(tagName) || !TryParseNormalizedVersion(tagName, out _))
            return null;

        string? exeUrl = null;
        string? latestJsonUrl = null;
        if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsProp.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                var dl = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                if (string.Equals(name, "latest.json", StringComparison.OrdinalIgnoreCase))
                    latestJsonUrl = dl;
                else if (string.Equals(name, "SmartTV.exe", StringComparison.OrdinalIgnoreCase))
                    exeUrl = dl;
            }
        }

        if (!string.IsNullOrWhiteSpace(latestJsonUrl))
        {
            try
            {
                return await FetchFromManifestUrlAsync(latestJsonUrl, ct).ConfigureAwait(false);
            }
            catch
            {
                // Fall back to direct SmartTV.exe asset from release metadata
            }
        }

        if (string.IsNullOrWhiteSpace(exeUrl))
            return null;

        return new UpdateInfo
        {
            Version = tagName.Trim().TrimStart('v', 'V'),
            DownloadUrl = exeUrl,
            ReleaseNotes = root.TryGetProperty("body", out var bodyProp) ? (bodyProp.GetString() ?? string.Empty) : string.Empty,
            PublishedAt = root.TryGetProperty("published_at", out var pubProp) ? (pubProp.GetString() ?? string.Empty) : string.Empty
        };
    }

    private static bool TryParseNormalizedVersion(string raw, out Version normalized)
    {
        normalized = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var clean = raw.Trim().TrimStart('v', 'V');
        var dashIdx = clean.IndexOf('-');
        if (dashIdx >= 0) clean = clean[..dashIdx];
        if (!Version.TryParse(clean, out var parsed)) return false;
        normalized = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
        return true;
    }

    private static bool IsRemoteNewer(string remoteVersionStr)
    {
        if (!TryParseNormalizedVersion(remoteVersionStr, out var remoteNormalized))
            return false;
        var local = CurrentVersion;
        var localNormalized = new Version(local.Major, local.Minor, Math.Max(0, local.Build));
        return remoteNormalized > localNormalized;
    }

    private static bool IsVersionGreater(string a, string b)
    {
        if (!TryParseNormalizedVersion(a, out var va)) return false;
        if (!TryParseNormalizedVersion(b, out var vb)) return true;
        return va > vb;
    }

    /// <summary>
    /// Downloads the update to SmartTV.exe.download, validates SHA-256, swaps binaries
    /// (SmartTV.exe -> SmartTV.exe.old, SmartTV.exe.download -> SmartTV.exe),
    /// launches the updated executable with --updated --wait-pid={PID}, and returns true.
    /// </summary>
    public async Task<bool> DownloadAndApplyUpdateAsync(
        UpdateInfo update,
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default,
        string? extraLaunchArgs = null,
        bool launchAfterApply = true)
    {
        if (update is null)
            throw new ArgumentNullException(nameof(update));

        var currentExePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExePath) || !File.Exists(currentExePath))
            throw new InvalidOperationException("Não foi possível localizar o executável atual.");

        var downloadPath = currentExePath + ".download";
        var oldPath = currentExePath + ".old";

        progress?.Report(new UpdateProgress(0, null, 0, "Baixando atualização..."));

        try
        {
            using (var response = await _httpClient.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct)
                       .ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();

                var totalBytes = response.Content.Headers.ContentLength;
                await using var contentStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var fileStream = new FileStream(downloadPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct).ConfigureAwait(false);
                    totalRead += bytesRead;

                    var pct = totalBytes is > 0 ? Math.Min(100.0, (double)totalRead / totalBytes.Value * 100.0) : 0.0;
                    progress?.Report(new UpdateProgress(totalRead, totalBytes, pct, "Baixando atualização..."));
                }
            }

            // Validate SHA-256 if provided in manifest
            if (!string.IsNullOrWhiteSpace(update.Sha256))
            {
                progress?.Report(new UpdateProgress(0, null, 100, "Verificando integridade (SHA-256)..."));
                var actualHash = await ComputeFileSha256Async(downloadPath, ct).ConfigureAwait(false);
                var expectedHash = update.Sha256.Trim().ToLowerInvariant();

                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(downloadPath);
                    throw new InvalidOperationException("Falha na verificação de integridade SHA-256 da atualização.");
                }
            }

            progress?.Report(new UpdateProgress(0, null, 100, "Aplicando atualização..."));

            TryDeleteFile(oldPath);
            File.Move(currentExePath, oldPath);

            try
            {
                File.Move(downloadPath, currentExePath);
            }
            catch
            {
                // Roll back if moving the new binary fails
                if (File.Exists(oldPath) && !File.Exists(currentExePath))
                    File.Move(oldPath, currentExePath);
                throw;
            }

            if (launchAfterApply)
            {
                LaunchUpdatedProcess(currentExePath, extraLaunchArgs);
            }

            return true;
        }
        catch
        {
            TryDeleteFile(downloadPath);
            throw;
        }
    }

    /// <summary>
    /// Runs at application startup to wait for the previous instance (if --wait-pid is passed)
    /// and remove SmartTV.exe.old and any leftover SmartTV.exe.download files.
    /// </summary>
    public static void CleanupOldBinaryIfPresent(string[] args)
    {
        try
        {
            if (args is not null)
            {
                foreach (var arg in args)
                {
                    if (arg.StartsWith("--wait-pid=", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(arg["--wait-pid=".Length..], out var oldPid))
                    {
                        try
                        {
                            using var oldProcess = Process.GetProcessById(oldPid);
                            oldProcess.WaitForExit(5000);
                        }
                        catch
                        {
                            // Process already exited
                        }
                    }
                }
            }

            var currentExePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentExePath))
                return;

            TryDeleteFile(currentExePath + ".old");
            TryDeleteFile(currentExePath + ".download");
        }
        catch
        {
            // Never block startup on cleanup errors
        }
    }

    public static void LaunchUpdatedProcess(string? exePath = null, string? extraLaunchArgs = null)
    {
        var targetPath = string.IsNullOrWhiteSpace(exePath) ? Environment.ProcessPath : exePath;
        if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath)) return;

        var currentPid = Environment.ProcessId;
        var launchArgs = string.IsNullOrWhiteSpace(extraLaunchArgs)
            ? $"--updated --wait-pid={currentPid}"
            : $"--updated {extraLaunchArgs.Trim()} --wait-pid={currentPid}";

        Process.Start(new ProcessStartInfo
        {
            FileName = targetPath,
            Arguments = launchArgs,
            UseShellExecute = true
        });
    }

    private static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken ct)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup failures
        }
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
