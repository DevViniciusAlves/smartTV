using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using SmartTV.Core.Models;

namespace SmartTV.WebEngine;

public sealed class WebViewHost : UserControl, IDisposable
{
    private const string TvUserAgent =
        "Mozilla/5.0 (Roku; U; Roku OS 11.5; en) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/99.0.4844.84 Safari/537.36";

    private readonly WebView2 _webView;
    private readonly System.Threading.SemaphoreSlim _initLock = new(1, 1);
    private long _lastSeekAtMs;
    private string? _lastSeekArrowAction;
    private long _lastSeekArrowTapAtMs;
    private CoreWebView2Environment? _environment;
    private string? _defaultUserAgent;
    private bool _isInitialized;
    private bool _disposed;

    public StreamProfile? CurrentStream { get; private set; }
    public event Action<string>? NavigationCompleted;
    public event Action<string>? NavigationError;
    public event Action<string>? ShortcutRequested;

    public WebViewHost()
    {
        _webView = new WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 14, 20),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        Content = _webView;
    }

    public static string UserDataFolderPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SmartTV",
            "WebView2Profile");

    public async Task InitializeAsync()
    {
        if (_isInitialized) return;

        await _initLock.WaitAsync();
        try
        {
            if (_isInitialized) return;

            Directory.CreateDirectory(UserDataFolderPath);

            var options = new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required --disable-features=msEdgeMouseGestureSupported",
                AreBrowserExtensionsEnabled = true
            };

            _environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: UserDataFolderPath,
                options: options);

            await _webView.EnsureCoreWebView2Async(_environment);

            var core = _webView.CoreWebView2;
            _defaultUserAgent = core.Settings.UserAgent;

            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = true;

            // Google rejects sign-in under the YouTube TV (Roku) UA with
            // "browser may not be secure". Present the default Edge UA on
            // accounts.google.com navigations, restore the profile UA after.
            core.NavigationStarting += (_, args) =>
            {
                try
                {
                    if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri))
                    {
                        bool isGoogleAuth = uri.Host.Contains("accounts.google.com", StringComparison.OrdinalIgnoreCase);
                        string desired = isGoogleAuth
                            ? (_defaultUserAgent ?? core.Settings.UserAgent)
                            : (CurrentStream?.UseTvUserAgent == true ? TvUserAgent : (_defaultUserAgent ?? core.Settings.UserAgent));
                        if (!string.Equals(core.Settings.UserAgent, desired, StringComparison.Ordinal))
                        {
                            core.Settings.UserAgent = desired;
                        }
                    }
                }
                catch
                {
                    // Best-effort UA switch; navigation proceeds either way.
                }
            };

            await InstallBundledExtensionsAsync(core.Profile);

            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                // Extension first-run pages (e.g. AdGuard welcome tab) must
                // not hijack the stream being opened.
                if (!string.IsNullOrWhiteSpace(args.Uri) &&
                    !args.Uri.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) &&
                    !args.Uri.Contains("welcome.adguard.com", StringComparison.OrdinalIgnoreCase))
                {
                    core.Navigate(args.Uri);
                }
            };

        core.NavigationCompleted += async (_, args) =>
        {
            if (args.IsSuccess)
            {
                try
                {
                    await core.ExecuteScriptAsync(LoadScript("spatial-nav.js", FallbackSpatialNavJs));
                    await core.ExecuteScriptAsync(LoadScript("player-hooks.js", FallbackPlayerHooksJs));
                    await core.ExecuteScriptAsync(ShortcutListenerJs);
                    await core.ExecuteScriptAsync(LoadScript("tv-polish.js", FallbackTvPolishJs));
                }
                catch { }
                NavigationCompleted?.Invoke(core.Source ?? string.Empty);
            }
            else
            {
                NavigationError?.Invoke($"Erro de navegação ({args.WebErrorStatus})");
            }
        };

            core.WebMessageReceived += (_, args) =>
            {
                try
                {
                    var msg = args.TryGetWebMessageAsString();
                    if (!string.IsNullOrWhiteSpace(msg) && msg.StartsWith("SHORTCUT:", StringComparison.Ordinal))
                    {
                        ShortcutRequested?.Invoke(msg.Substring("SHORTCUT:".Length));
                    }
                }
                catch { }
            };

            await core.AddScriptToExecuteOnDocumentCreatedAsync(LoadScript("tv-polish.js", FallbackTvPolishJs));
            await core.AddScriptToExecuteOnDocumentCreatedAsync(LoadScript("spatial-nav.js", FallbackSpatialNavJs));
            await core.AddScriptToExecuteOnDocumentCreatedAsync(LoadScript("player-hooks.js", FallbackPlayerHooksJs));
            await core.AddScriptToExecuteOnDocumentCreatedAsync(ShortcutListenerJs);

            _isInitialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private static string ExtensionsFolderPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SmartTV", "Extensions");

    private async Task InstallBundledExtensionsAsync(CoreWebView2Profile profile)
    {
        try
        {
            string? extensionDir = await Task.Run(ExtractBundledExtension);
            if (string.IsNullOrWhiteSpace(extensionDir)) return;
            await profile.AddBrowserExtensionAsync(extensionDir);
        }
        catch
        {
            // Ad-block extension is best-effort: never block stream startup.
        }
    }

    private static string? ExtractBundledExtension()
    {
        const string fileName = "AdGuardBlocker.zip";
        var assembly = typeof(WebViewHost).Assembly;
        string? resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase));
        if (resourceName == null) return null;

        using Stream? zipStream = assembly.GetManifestResourceStream(resourceName);
        if (zipStream == null) return null;

        string dir = Path.Combine(ExtensionsFolderPath, "AdGuardBlocker-" + zipStream.Length);
        string manifest = Path.Combine(dir, "manifest.json");
        string marker = Path.Combine(dir, ".smarttv-ext-ok");
        if (File.Exists(manifest) && File.Exists(marker)) return dir;

        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);

        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
        var names = archive.Entries.Select(e => e.FullName).ToList();
        string prefix = "";
        if (names.Count > 0 && names.All(n => n.Contains('/')))
        {
            string first = names[0].Split('/')[0];
            if (names.All(n => n.StartsWith(first + "/", StringComparison.Ordinal)) &&
                names.Any(n => n == first + "/manifest.json"))
            {
                prefix = first + "/";
            }
        }

        string root = Path.GetFullPath(dir);
        foreach (var entry in archive.Entries)
        {
            string rel = prefix.Length > 0 && entry.FullName.StartsWith(prefix, StringComparison.Ordinal)
                ? entry.FullName.Substring(prefix.Length)
                : entry.FullName;
            if (string.IsNullOrWhiteSpace(rel)) continue;

            string dest = Path.GetFullPath(Path.Combine(dir, rel));
            if (!dest.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(dest, root, StringComparison.OrdinalIgnoreCase))
            {
                continue; // zip-slip guard
            }

            if (rel.EndsWith("/"))
            {
                Directory.CreateDirectory(dest);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }

        if (!File.Exists(manifest)) return null;
        File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
        return dir;
    }

    public async Task OpenStreamAsync(StreamProfile profile)
    {
        if (!_isInitialized)
        {
            await InitializeAsync();
        }

        CurrentStream = profile;
        var core = _webView.CoreWebView2;

        // Apply Smart TV User-Agent ONLY for YouTube (UseTvUserAgent == true).
        // Keep native Edge User-Agent for Netflix, Prime Video, Disney+, Max to preserve PlayReady DRM.
        core.Settings.UserAgent = profile.UseTvUserAgent
            ? TvUserAgent
            : (_defaultUserAgent ?? core.Settings.UserAgent);

        core.Navigate(profile.Url);
        _webView.Focus();
    }

    public void NavigateBlank()
    {
        CurrentStream = null;
        if (_isInitialized && _webView.CoreWebView2 != null)
        {
            _webView.CoreWebView2.Navigate("about:blank");
        }
    }

    public async Task SetCursorHiddenAsync(bool hidden)
    {
        if (!_isInitialized || _webView.CoreWebView2 == null) return;
        try
        {
            await _webView.CoreWebView2.ExecuteScriptAsync(
                $"window.__smartTvPolish && window.__smartTvPolish.setCursorHidden({(hidden ? "true" : "false")});");
        }
        catch
        {
            // Ignore script errors on blank/unloaded pages
        }
    }

    public async Task ClearBrowsingCacheAsync()
    {
        if (!_isInitialized || _webView.CoreWebView2 == null) return;
        try
        {
            await _webView.CoreWebView2.Profile.ClearBrowsingDataAsync(
                CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage);
        }
        catch
        {
            // Best-effort cache cleanup
        }
    }

    public async Task<bool> IsPlayerActiveAsyncSafe()
    {
        if (!_isInitialized || _webView.CoreWebView2 == null) return false;
        try
        {
            return await IsPlayerActiveAsync();
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> SendNavigationActionAsync(string action, string? payload = null)
    {
        if (!_isInitialized || _webView.CoreWebView2 == null) return false;

        string currentUrl = _webView.CoreWebView2.Source ?? string.Empty;
        bool isYoutubeTv = CurrentStream?.UseTvUserAgent == true
            && currentUrl.Contains("/tv", StringComparison.OrdinalIgnoreCase);
        bool result = true;

        try
        {
            _webView.Focus();
            if (!isYoutubeTv)
            {
                await ExecAsync($"if(!window.__smartTvSpatialNav||window.__smartTvSpatialNav.v!==8){{{FallbackSpatialNavJs}}}");
                await ExecAsync($"if(!window.__smartTvPlayer||window.__smartTvPlayer.v!==3){{{FallbackPlayerHooksJs}}}");
            }

            switch (action.ToUpperInvariant())
            {
                case "UP":
                    if (isYoutubeTv) await DispatchCdpKeyAsync("ArrowUp", 38);
                    else await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.move('UP');");
                    break;
                case "DOWN":
                    if (isYoutubeTv) await DispatchCdpKeyAsync("ArrowDown", 40);
                    else await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.move('DOWN');");
                    break;
                case "LEFT":
                    if (isYoutubeTv) await DispatchCdpKeyAsync("ArrowLeft", 37);
                    else if (await IsPlayerActiveAsync() && !await IsInDialogScopeAsync()) await HandleDoubleTapSeekAsync("LEFT", -10, "ArrowLeft", 37);
                    else await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.move('LEFT');");
                    break;
                case "RIGHT":
                    if (isYoutubeTv) await DispatchCdpKeyAsync("ArrowRight", 39);
                    else if (await IsPlayerActiveAsync() && !await IsInDialogScopeAsync()) await HandleDoubleTapSeekAsync("RIGHT", 10, "ArrowRight", 39);
                    else await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.move('RIGHT');");
                    break;
                case "OK":
                case "KEY_ENTER":
                    if (isYoutubeTv)
                    {
                        await DispatchCdpKeyAsync("Enter", 13);
                    }
                    else if (action == "KEY_ENTER")
                    {
                        await DispatchCdpKeyAsync("Enter", 13);
                    }
                    else
                    {
                        // Activation chain: trusted CDP click at the focused
                        // element's center first; if the page fingerprint is
                        // unchanged afterwards, fall back to a synthetic
                        // pointer/mouse sequence on the element itself.
                        string actJson = await ExecAsync("window.__smartTvSpatialNav ? JSON.stringify(window.__smartTvSpatialNav.beginActivate()) : 'null'");
                        if (TryParseActivatePoint(actJson, out double clickX, out double clickY, out string fp))
                        {
                            await DispatchCdpMouseClickAsync(clickX, clickY);
                            await Task.Delay(400);
                            bool changed = await ActivationChangedAsync(fp);
                            if (!changed)
                            {
                                await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.fallbackActivate();");
                                await Task.Delay(300);
                                changed = await ActivationChangedAsync(fp);
                            }
                            await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.ensureFocus();");
                            result = changed;
                        }
                        else
                        {
                            await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.ok();");
                        }
                    }
                    break;
                case "BACK":
                    if (isYoutubeTv) await DispatchCdpKeyAsync("Escape", 27);
                    else
                    {
                        // TV-style back: trusted Escape first (streamers close
                        // their modal on it), then a trusted click on the
                        // close control when it is on screen. The modal X
                        // scrolls offscreen with the content, so it cannot
                        // be the primary path.
                        await DispatchCdpKeyAsync("Escape", 27);
                        await Task.Delay(600);
                        if (await IsInDialogScopeAsync())
                        {
                            string ptJson = await ExecAsync("window.__smartTvSpatialNav ? JSON.stringify(window.__smartTvSpatialNav.findClosePoint()) : 'null'");
                            if (TryParseClickPoint(ptJson, out double closeX, out double closeY))
                            {
                                await DispatchCdpMouseClickAsync(closeX, closeY);
                                await Task.Delay(400);
                            }
                            else
                            {
                                await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.back();");
                            }
                        }
                    }
                    break;
                case "PLAY_PAUSE":
                    if (isYoutubeTv) await DispatchCdpKeyAsync(" ", 32);
                    else await ExecAsync("window.__smartTvPlayer && window.__smartTvPlayer.playPause();");
                    break;
                case "REWIND":
                    if (isYoutubeTv || await IsPlayerActiveAsync()) await SeekAsync(-10, "ArrowLeft", 37);
                    else await ExecAsync("window.__smartTvPlayer && window.__smartTvPlayer.rewind();");
                    break;
                case "FORWARD":
                    if (isYoutubeTv || await IsPlayerActiveAsync()) await SeekAsync(10, "ArrowRight", 39);
                    else await ExecAsync("window.__smartTvPlayer && window.__smartTvPlayer.forward();");
                    break;
                case "SKIP_INTRO":
                    await ClickPlayerButtonAsync("skipIntro");
                    break;
                case "NEXT_EPISODE":
                    await ClickPlayerButtonAsync("nextEpisode");
                    break;
                case "OPEN_EPISODES":
                    result = await OpenEpisodesPanelAsync();
                    break;
                case "TEXT_INPUT":
                    if (!string.IsNullOrEmpty(payload))
                    {
                        string textJson = JsonSerializer.Serialize(new { text = payload });
                        await _webView.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText", textJson);
                    }
                    break;
                case "KEY_BACKSPACE":
                    await DispatchCdpKeyAsync("Backspace", 8);
                    break;
            }
        }
        catch
        {
            // Ignore transient script/CDP errors while page is navigating
            result = false;
        }

        return result;
    }

    private async Task DispatchCdpKeyAsync(string key, int keyCode)
    {
        var core = _webView.CoreWebView2;
        if (core == null) return;

        string downJson = JsonSerializer.Serialize(new
        {
            type = "keyDown",
            key,
            code = key == " " ? "Space" : key,
            windowsVirtualKeyCode = keyCode,
            nativeVirtualKeyCode = keyCode
        });

        string upJson = JsonSerializer.Serialize(new
        {
            type = "keyUp",
            key,
            code = key == " " ? "Space" : key,
            windowsVirtualKeyCode = keyCode,
            nativeVirtualKeyCode = keyCode
        });

        await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", downJson);
        await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", upJson);
    }

    private static bool TryParseClickPoint(string rawResult, out double x, out double y)
    {
        x = 0;
        y = 0;
        try
        {
            // ExecuteScriptAsync returns a JSON-encoded string (e.g. "\"{\\\"x\\\":120,\\\"y\\\":340}\"")
            var inner = JsonSerializer.Deserialize<string>(rawResult);
            if (string.IsNullOrWhiteSpace(inner) || inner == "null") return false;
            using var doc = JsonDocument.Parse(inner);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            x = doc.RootElement.GetProperty("x").GetDouble();
            y = doc.RootElement.GetProperty("y").GetDouble();
            return x > 0 && y > 0;
        }
        catch
        {
            return false;
        }
    }

    private async Task DispatchCdpMouseClickAsync(double x, double y)
    {
        var core = _webView.CoreWebView2;
        if (core == null) return;

        string moveJson = JsonSerializer.Serialize(new { type = "mouseMoved", x, y });
        string downJson = JsonSerializer.Serialize(new { type = "mousePressed", x, y, button = "left", clickCount = 1 });
        string upJson = JsonSerializer.Serialize(new { type = "mouseReleased", x, y, button = "left", clickCount = 1 });

        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", moveJson);
        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", downJson);
        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", upJson);
    }

    private async Task<bool> IsPlayerActiveAsync()
    {
        try
        {
            string raw = await ExecAsync("window.__smartTvPlayer && window.__smartTvPlayer.isPlayerActive ? String(window.__smartTvPlayer.isPlayerActive()) : 'false'");
            return raw != null && raw.Contains("true");
        }
        catch
        {
            return false;
        }
    }

    private async Task WakePlayerControlsAsync()
    {
        // Player overlays (Skip Intro / Next Episode) only render visibly
        // while the controls are awake; with the timeline auto-hidden they
        // sit at opacity 0 and cannot be clicked. A trusted mouse move
        // wakes the UI exactly like nudging the mouse on a PC.
        try
        {
            double cx = 640, cy = 360;
            string raw = await ExecAsync("JSON.stringify({w:window.innerWidth,h:window.innerHeight})");
            try
            {
                var inner = JsonSerializer.Deserialize<string>(raw);
                if (!string.IsNullOrWhiteSpace(inner))
                {
                    using var doc = JsonDocument.Parse(inner);
                    cx = doc.RootElement.GetProperty("w").GetDouble() / 2;
                    cy = doc.RootElement.GetProperty("h").GetDouble() / 2;
                }
            }
            catch { }

            var core = _webView.CoreWebView2;
            if (core == null) return;
            string move1 = JsonSerializer.Serialize(new { type = "mouseMoved", x = cx, y = cy });
            string move2 = JsonSerializer.Serialize(new { type = "mouseMoved", x = cx + 48, y = cy });
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", move1);
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", move2);
            await Task.Delay(700);
        }
        catch
        {
            // Best-effort wake; the button search proceeds regardless.
        }
    }

    private async Task ClickPlayerButtonAsync(string kind)
    {
        await WakePlayerControlsAsync();
        string ptJson = await ExecAsync($"window.__smartTvPlayer ? JSON.stringify(window.__smartTvPlayer.findButtonPoint('{kind}')) : 'null'");
        if (TryParseClickPoint(ptJson, out double clickX, out double clickY))
        {
            // Real trusted Chromium CDP mouse click at the button's center
            await DispatchCdpMouseClickAsync(clickX, clickY);
            await Task.Delay(250);
            await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.ensureFocus();");
        }
        else
        {
            await ExecAsync($"window.__smartTvPlayer && window.__smartTvPlayer.clickButton('{kind}');");
        }
    }

    private async Task<bool> OpenEpisodesPanelAsync()
    {
        // Best-effort: wake player controls, then find and click an Episodes/Seasons control.
        await WakePlayerControlsAsync();
        string ptJson = await ExecAsync("window.__smartTvPlayer ? JSON.stringify(window.__smartTvPlayer.findButtonPoint('episodes')) : 'null'");
        if (TryParseClickPoint(ptJson, out double clickX, out double clickY))
        {
            await DispatchCdpMouseClickAsync(clickX, clickY);
            await Task.Delay(350);
            await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.ensureFocus();");
            return true;
        }

        // Fallback: DOM click via player hook (no coordinates found)
        string raw = await ExecAsync("window.__smartTvPlayer && window.__smartTvPlayer.clickButton('episodes') ? 'true' : 'false'");
        if (raw != null && raw.Contains("true"))
        {
            await Task.Delay(250);
            await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.ensureFocus();");
            return true;
        }

        return false;
    }

    private async Task<bool> IsInDialogScopeAsync()
    {
        try
        {
            string raw = await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.isInDialogScope ? String(window.__smartTvSpatialNav.isInDialogScope()) : 'false'");
            return raw != null && raw.Contains("true");
        }
        catch
        {
            return false;
        }
    }

    private async Task<bool> ActivationChangedAsync(string fingerprint)
    {
        try
        {
            string fpJson = JsonSerializer.Serialize(fingerprint);
            string raw = await ExecAsync($"window.__smartTvSpatialNav && window.__smartTvSpatialNav.activationChanged({fpJson}) ? 'true' : 'false'");
            return raw != null && raw.Contains("true");
        }
        catch
        {
            return false;
        }
    }

    private async Task HandleDoubleTapSeekAsync(string dir, int deltaSeconds, string key, int keyCode)
    {
        long now = Environment.TickCount64;
        if (string.Equals(_lastSeekArrowAction, dir, StringComparison.Ordinal) &&
            now - _lastSeekArrowTapAtMs <= 650)
        {
            _lastSeekArrowTapAtMs = 0;
            _lastSeekArrowAction = null;
            await SeekAsync(deltaSeconds, key, keyCode);
            return;
        }

        _lastSeekArrowAction = dir;
        _lastSeekArrowTapAtMs = now;
    }

    private async Task SeekAsync(int deltaSeconds, string key, int keyCode)
    {
        // Anti-D7375 seek: ONE trusted arrow key per interval, dispatched
        // only while the video is not already seeking. Issuing a second
        // seek into a pending MSE seek (JS verify-and-retry did exactly
        // that) is what surfaced as Netflix error D7375. No JS fallback
        // seek after dispatch — the native arrow is the only seek.
        long now = Environment.TickCount64;
        if (now - _lastSeekAtMs < 1200) return;
        _lastSeekAtMs = now;

        for (int i = 0; i < 10; i++)
        {
            bool seeking = false;
            try
            {
                string raw = await ExecAsync("window.__smartTvPlayer && window.__smartTvPlayer.isSeeking ? String(window.__smartTvPlayer.isSeeking()) : 'false'");
                seeking = raw != null && raw.Contains("true");
            }
            catch
            {
                break;
            }
            if (!seeking) break;
            await Task.Delay(250);
        }

        _ = deltaSeconds; // native arrow keys carry the direction; delta kept for call-site clarity
        await DispatchCdpKeyAsync(key, keyCode);
    }

    private static bool TryParseActivatePoint(string rawResult, out double x, out double y, out string fingerprint)
    {
        x = 0;
        y = 0;
        fingerprint = string.Empty;
        try
        {
            var inner = JsonSerializer.Deserialize<string>(rawResult);
            if (string.IsNullOrWhiteSpace(inner) || inner == "null") return false;
            using var doc = JsonDocument.Parse(inner);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            x = doc.RootElement.GetProperty("x").GetDouble();
            y = doc.RootElement.GetProperty("y").GetDouble();
            if (doc.RootElement.TryGetProperty("fp", out var fp) && fp.ValueKind == JsonValueKind.String)
            {
                fingerprint = fp.GetString() ?? string.Empty;
            }
            return x > 0 && y > 0;
        }
        catch
        {
            return false;
        }
    }

    private Task<string> ExecAsync(string script)
    {
        return _webView.CoreWebView2.ExecuteScriptAsync(script);
    }

    private static string LoadScript(string fileName, string fallback)
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "WebEngine", "Scripts", fileName);
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }
        catch
        {
            // Fall back to embedded copy
        }
        return fallback;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _webView.Dispose();
    }

    private const string ShortcutListenerJs = @"
(function(){if(window.__smartTvShortcuts)return;window.__smartTvShortcuts=true;window.addEventListener('keydown',function(e){const ae=document.activeElement;const tag=(ae&&ae.tagName||'').toLowerCase();const typing=tag==='input'||tag==='textarea'||(ae&&ae.isContentEditable);if(e.ctrlKey||e.altKey||e.metaKey)return;if(e.key==='f'||e.key==='F'){if(typing)return;e.preventDefault();e.stopPropagation();window.chrome&&window.chrome.webview&&window.chrome.webview.postMessage('SHORTCUT:QUICK_MENU');}else if(e.key==='F11'){e.preventDefault();e.stopPropagation();window.chrome&&window.chrome.webview&&window.chrome.webview.postMessage('SHORTCUT:TOGGLE_FULLSCREEN');}else if(e.key==='Home'&&!typing){e.preventDefault();window.chrome&&window.chrome.webview&&window.chrome.webview.postMessage('SHORTCUT:HOME');}},true);})();
";

    private const string FallbackTvPolishJs = @"
(function(){if(window.__smartTvPolish)return;try{Object.defineProperty(document,'hidden',{get:()=>false,configurable:true});Object.defineProperty(document,'visibilityState',{get:()=>'visible',configurable:true});}catch(_){}const id='smarttv-polish-style';function inj(){if(document.getElementById(id))return;const s=document.createElement('style');s.id=id;s.textContent='html,body{scrollbar-width:none!important;-ms-overflow-style:none!important;}::-webkit-scrollbar{display:none!important;width:0!important;height:0!important;}html.smarttv-cursor-hidden,html.smarttv-cursor-hidden *{cursor:none!important;}';(document.head||document.documentElement).appendChild(s);}if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',inj,{once:true});else inj();window.__smartTvPolish={setCursorHidden(h){inj();document.documentElement.classList.toggle('smarttv-cursor-hidden',!!h);}};})();";

    private const string FallbackPlayerHooksJs = @"
(function(){if(window.__smartTvPlayer&&window.__smartTvPlayer.v===3)return;function fv(){const vs=Array.from(document.querySelectorAll('video'));if(!vs.length)return null;let best=null,bs=-1;for(const v of vs){const r=v.getBoundingClientRect();if(r.width<=0||r.height<=0)continue;const a=r.width*r.height+(!v.paused&&v.readyState>=2?1e6:0)+(!v.muted&&v.volume>0?5e5:0);if(a>bs){bs=a;best=v;}}return best;}function isPlayerActive(){const v=fv();if(!v)return false;const r=v.getBoundingClientRect();if(r.width<innerWidth*0.65||r.height<innerHeight*0.55)return false;const path=(location.pathname||'').toLowerCase();if(/\/watch(\/|$|\?)|\/video\/|\/play\/|\/player\//i.test(path))return v.readyState>=1;if(v.muted||v.volume===0||v.readyState<2)return false;const cards=document.querySelectorAll('.title-card,.slider-item,[data-testid*=""card""],[data-testid*=""tile""]');let visC=0;for(const c of cards){const cr=c.getBoundingClientRect();if(cr.width>60&&cr.height>60&&cr.bottom>0&&cr.top<innerHeight){visC++;if(visC>=6)return false;}}return r.width>=innerWidth*0.78&&r.height>=innerHeight*0.68;}function playPause(){const v=fv();if(v){if(v.paused)v.play().catch(()=>{});else v.pause();return true;}document.dispatchEvent(new KeyboardEvent('keydown',{key:' ',code:'Space',keyCode:32,bubbles:true}));return true;}let lastSeekAt=0;function seek(d){const v=fv();if(!v||v.seeking)return false;const now=Date.now();if(now-lastSeekAt<350)return false;lastSeekAt=now;if(Number.isFinite(v.currentTime)){const t=Math.max(0,Math.min(Number.isFinite(v.duration)?v.duration:Infinity,v.currentTime+d));v.currentTime=t;return true;}const k=d<0?'ArrowLeft':'ArrowRight';document.dispatchEvent(new KeyboardEvent('keydown',{key:k,code:k,keyCode:d<0?37:39,bubbles:true}));return true;}const P={skipIntro:/pular\s+(a\s+)?(abertura|introdu[cç][aã]o|intro|recap|resumo)|skip\s+(intro|opening|recap)|saltar\s+(introducci[oó]n|apertura|intro)/i,nextEpisode:/pr[oó]ximo\s+(epis[oó]dio|cap[ií]tulo)|epis[oó]dio\s+seguinte|next\s+episode|siguiente\s+(episodio|cap[ií]tulo)|episodio\s+siguiente/i,episodes:/(\bepis[oó]dios?\b|\btemporad(a|as)\b|\bcap[ií]tulos?\b|\bseason(s)?\b|\bepisode(s)?\b|lista\s+de\s+epis[oó]dios|selecionar\s+temporada|ver\s+epis[oó]dios)/i};function vis(e){if(!e||!e.isConnected)return false;const r=e.getBoundingClientRect();if(r.width<=0||r.height<=0)return false;const s=getComputedStyle(e);return s.display!=='none'&&s.visibility!=='hidden'&&parseFloat(s.opacity)>=0.08;}function fae(k){if(!isPlayerActive()&&k!=='episodes')return null;if(k==='episodes'){const ds=['[data-uia=""control-episodes""]','button[data-uia*=""episodes"" i]','[data-testid*=""episodes-button"" i]','[data-testid*=""episode-list"" i]','.atvwebplayersdk-episodes-button','button[aria-label*=""Episódios"" i]','button[aria-label*=""Episodios"" i]','button[aria-label*=""Episodes"" i]'];for(const sel of ds){try{const el=document.querySelector(sel);if(el&&vis(el))return el;}catch(_){}}}const re=P[k];if(!re)return null;for(const el of document.querySelectorAll('button, a, [role=""button""]')){const t=(((el.innerText||'')+' '+(el.getAttribute('aria-label')||'')+' '+(el.getAttribute('data-uia')||'')+' '+(el.title||'')).replace(/\s+/g,' ').trim());if(!t)continue;if(k==='episodes'&&P.nextEpisode.test(t))continue;if(re.test(t)&&vis(el))return el;}return null;}function fbp(k){const el=fae(k);if(!el)return null;try{el.scrollIntoView({behavior:'instant',block:'nearest',inline:'nearest'});}catch(_){}const r=el.getBoundingClientRect();return r.width>0&&r.height>0?{x:Math.round(r.left+r.width/2),y:Math.round(r.top+r.height/2)}:null;}function cb(k){const el=fae(k);if(!el)return false;el.click();return true;}window.__smartTvPlayer={v:3,playPause,rewind:()=>seek(-10),forward:()=>seek(10),seekBy:(d)=>seek(d),currentTime:()=>{const v=fv();return v&&Number.isFinite(v.currentTime)?v.currentTime:-1;},isSeeking:()=>{const v=fv();return !!(v&&v.seeking);},isPlayerActive,findButtonPoint:fbp,clickButton:cb};})();";

    private const string FallbackSpatialNavJs = @"
(function(){
  if(window.__smartTvSpatialNav && window.__smartTvSpatialNav.v===8) return;
  const FC='smarttv-dpad-focus', SID='smarttv-spatial-nav-style';
  let cur=null;

  function inj(){
    if(document.getElementById(SID)) return;
    const s=document.createElement('style');
    s.id=SID;
    s.textContent='.'+FC+'{outline:3.5px solid #38BDF8!important;outline-offset:3px!important;box-shadow:0 0 0 5px rgba(56,189,248,.38),0 0 24px rgba(56,189,248,.75)!important;border-radius:10px!important;z-index:99999!important;transition:box-shadow .12s ease!important;}*:focus:not(input):not(textarea):not(.'+FC+'){outline:none!important;}';
    (document.head||document.documentElement).appendChild(s);
  }

  function clearAllFocusClasses(exceptEl){
    try{ const prevs=document.querySelectorAll('.'+FC); for(const el of prevs){ if(el!==exceptEl) el.classList.remove(FC); } }catch(_){}
  }

  function isJunkLink(e){
    if(e.tagName!=='A') return false;
    if(e.closest('header,nav,[role=navigation]')) return false;
    if(e.querySelector('img,svg,picture,video')) return false;
    if(e.closest('.previewModal--tags,[data-uia*=tags],.tag-item,.evidence-tags,footer,.member-footer')) return true;
    const st=getComputedStyle(e), r=e.getBoundingClientRect();
    return st.display==='inline' || r.height<24;
  }

  function isVisible(e){
    if(!e||!e.isConnected) return false;
    if(isJunkLink(e)) return false;
    const st=getComputedStyle(e);
    if(st.display==='none'||st.visibility==='hidden'||parseFloat(st.opacity)<0.08||st.pointerEvents==='none') return false;
    const r=e.getBoundingClientRect();
    if(r.width<20||r.height<20) return false;
    if(r.right<=12||r.left>=innerWidth-12||r.bottom<=-120||r.top>=innerHeight+200) return false;
    return true;
  }

  function getScope(){
    const sels='[role=dialog],[aria-modal=true],.previewModal--wrapper,.previewModal--container,.detail-modal,[data-testid=modal],[data-uia=previewModal],[data-uia*=episode-list i],[data-uia*=episodes-modal i],.watch-video--episodes-container,[data-testid*=episode-list i],[class*=EpisodeList i]';
    const ms=Array.from(document.querySelectorAll(sels)).filter(m=>{
      if(!m.isConnected) return false;
      const st=getComputedStyle(m);
      if(st.display==='none'||st.visibility==='hidden'||parseFloat(st.opacity)<0.08) return false;
      const r=m.getBoundingClientRect();
      return r.width>260&&r.height>200;
    });
    if(ms.length){
      let best=ms[0],bestArea=-1;
      for(const m of ms){
        const r=m.getBoundingClientRect();
        const area=Math.min(r.width,innerWidth)*Math.min(r.height,innerHeight);
        if(area>bestArea){bestArea=area;best=m;}
      }
      return best;
    }
    const closeBtn=document.querySelector('button[aria-label*=close i],button[aria-label*=fechar i],[data-testid*=close i]');
    if(closeBtn && isVisible(closeBtn)){
      let p=closeBtn.parentElement;
      while(p && p!==document.body && p!==document.documentElement){
        const r=p.getBoundingClientRect();
        if(r.width>=innerWidth*0.35 && r.height>=innerHeight*0.4 && r.width<innerWidth*0.98){
          const st=getComputedStyle(p);
          if(st.position==='fixed'||st.position==='absolute') return p;
        }
        if(r.width>=innerWidth*0.98) break;
        p=p.parentElement;
      }
    }
    return document;
  }

  function getScrollable(startEl, vertical){
    let p=startEl;
    while(p && p!==document.body && p!==document.documentElement){
      const st=getComputedStyle(p);
      if(vertical && (st.overflowY==='auto'||st.overflowY==='scroll') && p.scrollHeight>p.clientHeight+16) return p;
      if(!vertical && p.scrollWidth>p.clientWidth+16 && (st.overflowX==='auto'||st.overflowX==='scroll'||st.overflowX==='overlay')) return p;
      p=p.parentElement;
    }
    return window;
  }

  function getFocusable(){
    const sc=getScope();
    const sel=[
      'button:not([disabled])',
      '[role=button]:not([aria-disabled=true])',
      'a[href]',
      'input:not([disabled]):not([type=hidden])',
      'textarea:not([disabled])',
      'select:not([disabled])',
      '.slider-item a',
      '.title-card-container a',
      '.title-card a',
      '[data-testid*=card]',
      '[data-testid*=tile]',
      '[data-testid*=set-item]',
      '.titleCardList--container',
      '.episodeSelector-container .titleCard-imageWrapper',
      '[data-uia*=episode i] a',
      '[data-uia*=episode-item i]',
      '[class*=episode i] a',
      '[class*=episode-row i]',
      '[tabindex=""0""]'
    ].join(',');
    const raw=Array.from(sc.querySelectorAll(sel)).filter(isVisible);
    const out=[];
    for(const e of raw){
      const r=e.getBoundingClientRect();
      if(r.width>innerWidth*0.96 && r.height>innerHeight*0.96) continue;
      const cls=(e.className && typeof e.className==='string')?e.className:'';
      if(/handleNext|handlePrev/i.test(cls)) continue;
      const dup=out.some(o=>{
        const or=o.getBoundingClientRect();
        const ix=Math.max(0,Math.min(r.right,or.right)-Math.max(r.left,or.left));
        const iy=Math.max(0,Math.min(r.bottom,or.bottom)-Math.max(r.top,or.top));
        const minArea=Math.min(r.width*r.height,or.width*or.height);
        return minArea>0 && (ix*iy)/minArea>0.55;
      });
      if(!dup) out.push(e);
    }
    return out;
  }

  function setFocus(e){
    if(!e) return;
    inj();
    clearAllFocusClasses(e);
    cur=e;
    cur.classList.add(FC);
    if(document.activeElement && document.activeElement!==cur && document.activeElement!==document.body){
      try{ document.activeElement.blur(); }catch(_){}
    }
    try{ cur.focus({preventScroll:true}); }catch(_){}
    const r=cur.getBoundingClientRect();
    if(r.top<70 || r.bottom>innerHeight-50){
      try{ cur.scrollIntoView({behavior:'smooth',block:'center',inline:'nearest'}); }catch(_){
        try{ cur.scrollIntoView({block:'nearest',inline:'nearest'}); }catch(__){}
      }
    }
  }

  function ensureFocus(){
    const sc=getScope();
    if(cur && isVisible(cur) && (sc===document || sc.contains(cur))){
      clearAllFocusClasses(cur);
      if(!cur.classList.contains(FC)) cur.classList.add(FC);
      const cr=cur.getBoundingClientRect();
      if(cr.bottom>0 && cr.top<innerHeight && cr.right>0 && cr.left<innerWidth) return cur;
    }
    const c=getFocusable();
    if(!c.length) return null;
    const pri=c.find(e=>/continuar|assistir|play|reproduzir/i.test((e.innerText||e.getAttribute('aria-label')||'')));
    setFocus(pri||c[0]);
    return pri||c[0];
  }

  function edgeDist(cr, r, dir){
    const cx=cr.left+cr.width/2, cy=cr.top+cr.height/2;
    const ex=r.left+r.width/2, ey=r.top+r.height/2;
    if(dir==='RIGHT'){
      if(ex <= cx + 10) return null;
      const gap=r.left - cr.right;
      const yOverlap=Math.min(cr.bottom,r.bottom)-Math.max(cr.top,r.top);
      const maxH=Math.max(cr.height,r.height);
      const sameBand=yOverlap>Math.min(cr.height,r.height)*0.25 || Math.abs(ey-cy)<=maxH*0.55;
      const perp=yOverlap>0 ? Math.abs(ey-cy)*0.25 : Math.min(Math.abs(r.top-cr.bottom), Math.abs(cr.top-r.bottom));
      return { primary: Math.max(0, gap >= -16 ? gap : ex-cx), perp, sameBand };
    }
    if(dir==='LEFT'){
      if(ex >= cx - 10) return null;
      const gap=cr.left - r.right;
      const yOverlap=Math.min(cr.bottom,r.bottom)-Math.max(cr.top,r.top);
      const maxH=Math.max(cr.height,r.height);
      const sameBand=yOverlap>Math.min(cr.height,r.height)*0.25 || Math.abs(ey-cy)<=maxH*0.55;
      const perp=yOverlap>0 ? Math.abs(ey-cy)*0.25 : Math.min(Math.abs(r.top-cr.bottom), Math.abs(cr.top-r.bottom));
      return { primary: Math.max(0, gap >= -16 ? gap : cx-ex), perp, sameBand };
    }
    if(dir==='DOWN'){
      if(ey <= cy + 10) return null;
      const gap=r.top - cr.bottom;
      const xOverlap=Math.min(cr.right,r.right)-Math.max(cr.left,r.left);
      const maxW=Math.max(cr.width,r.width);
      const sameBand=xOverlap>0 || Math.abs(ex-cx)<=maxW*0.6;
      const perp=xOverlap>0 ? Math.abs(ex-cx)*0.3 : Math.min(Math.abs(r.left-cr.right), Math.abs(cr.left-r.right));
      return { primary: Math.max(0, gap >= -16 ? gap : ey-cy), perp, sameBand };
    }
    if(dir==='UP'){
      if(ey >= cy - 10) return null;
      const gap=cr.top - r.bottom;
      const xOverlap=Math.min(cr.right,r.right)-Math.max(cr.left,r.left);
      const maxW=Math.max(cr.width,r.width);
      const sameBand=xOverlap>0 || Math.abs(ex-cx)<=maxW*0.6;
      const perp=xOverlap>0 ? Math.abs(ex-cx)*0.3 : Math.min(Math.abs(r.left-cr.right), Math.abs(cr.left-r.right));
      return { primary: Math.max(0, gap >= -16 ? gap : cy-ey), perp, sameBand };
    }
    return null;
  }

  function triggerCarouselBtn(el, dir){
    const isR=(dir==='RIGHT');
    const sel = isR
      ? '.handleNext,[data-uia*=""next"" i],[data-testid*=""next"" i],[data-testid*=""right"" i],button[aria-label*=""próximo"" i],button[aria-label*=""next"" i],button[aria-label*=""mais títulos"" i],button[aria-label*=""see more"" i]'
      : '.handlePrev,[data-uia*=""prev"" i],[data-testid*=""prev"" i],[data-testid*=""left"" i],button[aria-label*=""anterior"" i],button[aria-label*=""prev"" i]';
    let p=el.parentElement;
    for(let d=0; d<8 && p && p!==document.body; d++){
      const btn=p.querySelector(sel);
      if(btn && btn!==el){
        const br=btn.getBoundingClientRect();
        if(br.width>0 && br.height>0){
          const rowTop=el.getBoundingClientRect().top;
          try{ btn.click(); }catch(_){}
          setTimeout(()=>{
            try{
              const items=getFocusable().filter(x=>Math.abs(x.getBoundingClientRect().top-rowTop)<90);
              if(items.length){
                items.sort((a,b)=>a.getBoundingClientRect().left-b.getBoundingClientRect().left);
                setFocus(isR ? items[0] : items[items.length-1]);
              }
            }catch(_){}
          },380);
          return true;
        }
      }
      p=p.parentElement;
    }
    return false;
  }

  function move(dir){
    const c=ensureFocus();
    if(!c) return false;
    const cr=c.getBoundingClientRect();
    const isH=(dir==='LEFT'||dir==='RIGHT');
    const items=getFocusable();
    let bestSame=null, bestSameScore=Infinity;
    let bestAny=null, bestAnyScore=Infinity;

    for(const e of items){
      if(e===c) continue;
      const r=e.getBoundingClientRect();
      const d=edgeDist(cr, r, dir);
      if(!d) continue;
      const score = d.primary + d.perp * (isH ? 4.5 : 2.2);
      if(d.sameBand && score < bestSameScore){ bestSameScore=score; bestSame=e; }
      if(score < bestAnyScore){ bestAnyScore=score; bestAny=e; }
    }

    const chosen = isH ? bestSame : (bestSame || bestAny);
    if(chosen){ setFocus(chosen); return true; }

    const vert = !isH;
    const scroller = getScrollable(c, vert);
    if(vert){
      const delta = (dir==='DOWN' ? 1 : -1) * Math.round(innerHeight * 0.45);
      if(scroller===window) window.scrollBy({top:delta,behavior:'smooth'});
      else scroller.scrollBy({top:delta,behavior:'smooth'});
      return true;
    } else {
      if(scroller!==window){
        const before=scroller.scrollLeft;
        const delta = (dir==='RIGHT' ? 1 : -1) * Math.round(scroller.clientWidth * 0.65);
        scroller.scrollBy({left:delta,behavior:'smooth'});
        if(scroller.scrollLeft!==before) return true;
      }
      if(triggerCarouselBtn(c, dir)) return true;
    }
    return false;
  }

  function getClickPoint(){
    const e=ensureFocus();
    if(!e) return null;
    const r=e.getBoundingClientRect();
    if(r.width<=0||r.height<=0) return null;
    return { x: Math.round(r.left + r.width/2), y: Math.round(r.top + r.height/2), tag:e.tagName };
  }

  function activationFingerprint(){
    let v='',best=null,bs=-1;
    for(const el of document.querySelectorAll('video')){ const r=el.getBoundingClientRect(),a=Math.max(0,r.width*r.height); if(a>bs){bs=a;best=el;} }
    if(best) v=(best.paused?'p':'r')+Math.floor(best.currentTime||0);
    const dialogs=document.querySelectorAll('[role=""dialog""],[aria-modal=""true""]').length;
    return location.href+'|'+document.title+'|'+dialogs+'|'+v;
  }

  function beginActivate(){
    const e=ensureFocus();
    if(!e) return null;
    const r=e.getBoundingClientRect();
    if(r.width<=0||r.height<=0) return null;
    return { x: Math.round(r.left + r.width/2), y: Math.round(r.top + r.height/2), tag:e.tagName, fp:activationFingerprint() };
  }

  function activationChanged(fp){
    if(!cur || !cur.isConnected || !isVisible(cur)) return true;
    return activationFingerprint() !== fp;
  }

  function fallbackActivate(){
    const e=ensureFocus();
    if(!e || !e.isConnected) return false;
    try{ e.focus({preventScroll:true}); }catch(_){}
    const o={bubbles:true,cancelable:true,composed:true};
    try{ e.dispatchEvent(new PointerEvent('pointerdown',{...o,pointerType:'mouse',button:0,buttons:1})); }catch(_){}
    try{ e.dispatchEvent(new MouseEvent('mousedown',{...o,button:0,buttons:1})); }catch(_){}
    try{ e.dispatchEvent(new PointerEvent('pointerup',{...o,pointerType:'mouse',button:0,buttons:0})); }catch(_){}
    try{ e.dispatchEvent(new MouseEvent('mouseup',{...o,button:0,buttons:0})); }catch(_){}
    try{ e.dispatchEvent(new MouseEvent('click',{...o,button:0,buttons:0})); }catch(_){}
    if(e.tagName==='A' && e.href){ try{ e.click(); }catch(_){} }
    return true;
  }

  function isInDialogScope(){ return getScope() !== document; }

  function ok(){
    const e=ensureFocus();
    if(!e) return false;
    e.click();
    setTimeout(()=>ensureFocus(), 320);
    return true;
  }

  function back(){
    const sc=getScope();
    if(sc!==document){
      const closeBtn=sc.querySelector('button[aria-label*=close i],button[aria-label*=fechar i],.previewModal-close,[data-uia=previewModal-closebtn],[data-testid=close-button]');
      if(closeBtn){
        const o={bubbles:true,cancelable:true,composed:true};
        try{ closeBtn.dispatchEvent(new PointerEvent('pointerdown',{...o,pointerType:'mouse',button:0,buttons:1})); }catch(_){}
        try{ closeBtn.dispatchEvent(new MouseEvent('mousedown',{...o,button:0,buttons:1})); }catch(_){}
        try{ closeBtn.dispatchEvent(new PointerEvent('pointerup',{...o,pointerType:'mouse',button:0,buttons:0})); }catch(_){}
        try{ closeBtn.dispatchEvent(new MouseEvent('mouseup',{...o,button:0,buttons:0})); }catch(_){}
        try{ closeBtn.dispatchEvent(new MouseEvent('click',{...o,button:0,buttons:0})); }catch(_){}
        try{ closeBtn.click(); }catch(_){}
        setTimeout(()=>ensureFocus(), 300);
        return true;
      }
    }
    document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',code:'Escape',keyCode:27,bubbles:true}));
    if(history.length>1){ history.back(); return true; }
    return false;
  }

  function inputText(t){
    const a=document.activeElement;
    if(a&&(a.tagName==='INPUT'||a.tagName==='TEXTAREA')){
      a.value=(a.value||'')+t;
      a.dispatchEvent(new Event('input',{bubbles:true}));
      return true;
    }
    return false;
  }
  function backspace(){
    const a=document.activeElement;
    if(a&&(a.tagName==='INPUT'||a.tagName==='TEXTAREA')){
      a.value=(a.value||'').slice(0,-1);
      a.dispatchEvent(new Event('input',{bubbles:true}));
      return true;
    }
    return false;
  }
  function enter(){ return ok(); }
  let lastScopeEl=null;
  function watchScopeChanges(){
    if(window.__smartTvScopeWatch) return;
    lastScopeEl=getScope();
    if(lastScopeEl!==document){
      setTimeout(()=>{ try{ ensureFocus(); }catch(_){} },300);
    }
    try{
      const obs=new MutationObserver(()=>{
        if(window.__smartTvScopeTimer) return;
        window.__smartTvScopeTimer=setTimeout(()=>{
          window.__smartTvScopeTimer=null;
          try{
            const sc=getScope();
            if(sc!==lastScopeEl){
              lastScopeEl=sc;
              clearAllFocusClasses(null);
              cur=null;
              ensureFocus();
            }
          }catch(_){}
        },250);
      });
      obs.observe(document.body,{childList:true,subtree:true});
      window.__smartTvScopeWatch=obs;
    }catch(_){}
  }
  if(document.body){ watchScopeChanges(); }
  else{ document.addEventListener('DOMContentLoaded',watchScopeChanges,{once:true}); }

  function findClosePoint(){
    const sc=getScope();
    if(sc===document) return null;
    const btn=sc.querySelector('button[aria-label*=close i],button[aria-label*=fechar i],[role=button][aria-label*=close i],[data-uia*=close i],[data-testid*=close i],.previewModal-close');
    if(!btn) return null;
    const r=btn.getBoundingClientRect();
    if(r.width<=0||r.height<=0||r.bottom<=0||r.top>=innerHeight||r.right<=0||r.left>=innerWidth) return null;
    return { x: Math.round(r.left+r.width/2), y: Math.round(r.top+r.height/2) };
  }

  window.__smartTvSpatialNav={v:8,move,ok,getClickPoint,back,inputText,backspace,enter,ensureFocus,beginActivate,activationChanged,fallbackActivate,isInDialogScope,findClosePoint};
})();";
}
