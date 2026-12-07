using System;
using System.IO;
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
                AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required --disable-features=msEdgeMouseGestureSupported"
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

            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (!string.IsNullOrWhiteSpace(args.Uri))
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
            await core.AddScriptToExecuteOnDocumentCreatedAsync(@"
                window.addEventListener('keydown', function(e) {
                    const tag = (document.activeElement && document.activeElement.tagName || '').toLowerCase();
                    const typing = tag === 'input' || tag === 'textarea' || (document.activeElement && document.activeElement.isContentEditable);
                    if (!typing && !e.ctrlKey && !e.altKey && (e.key === 'f' || e.key === 'F')) {
                        e.preventDefault();
                        window.chrome && window.chrome.webview && window.chrome.webview.postMessage('SHORTCUT:QUICK_MENU');
                    } else if (e.key === 'F11') {
                        e.preventDefault();
                        window.chrome && window.chrome.webview && window.chrome.webview.postMessage('SHORTCUT:TOGGLE_FULLSCREEN');
                    } else if (e.key === 'Home' && !typing) {
                        e.preventDefault();
                        window.chrome && window.chrome.webview && window.chrome.webview.postMessage('SHORTCUT:HOME');
                    }
                }, true);
            ");

            _isInitialized = true;
        }
        finally
        {
            _initLock.Release();
        }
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

    public async Task SendNavigationActionAsync(string action, string? payload = null)
    {
        if (!_isInitialized || _webView.CoreWebView2 == null) return;

        string currentUrl = _webView.CoreWebView2.Source ?? string.Empty;
        bool isYoutubeTv = CurrentStream?.UseTvUserAgent == true
            && currentUrl.Contains("/tv", StringComparison.OrdinalIgnoreCase);

        try
        {
            _webView.Focus();
            if (!isYoutubeTv)
            {
                await ExecAsync($"if(!window.__smartTvSpatialNav){{{FallbackSpatialNavJs}}}");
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
                    else await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.move('LEFT');");
                    break;
                case "RIGHT":
                    if (isYoutubeTv) await DispatchCdpKeyAsync("ArrowRight", 39);
                    else await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.move('RIGHT');");
                    break;
                case "OK":
                case "KEY_ENTER":
                    if (isYoutubeTv) await DispatchCdpKeyAsync("Enter", 13);
                    else if (action == "KEY_ENTER") await DispatchCdpKeyAsync("Enter", 13);
                    else await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.ok();");
                    break;
                case "BACK":
                    if (isYoutubeTv) await DispatchCdpKeyAsync("Escape", 27);
                    else await ExecAsync("window.__smartTvSpatialNav && window.__smartTvSpatialNav.back();");
                    break;
                case "PLAY_PAUSE":
                    if (isYoutubeTv) await DispatchCdpKeyAsync(" ", 32);
                    else await ExecAsync("window.__smartTvPlayer && window.__smartTvPlayer.playPause();");
                    break;
                case "REWIND":
                    if (isYoutubeTv) await DispatchCdpKeyAsync("ArrowLeft", 37);
                    else await ExecAsync("window.__smartTvPlayer && window.__smartTvPlayer.rewind();");
                    break;
                case "FORWARD":
                    if (isYoutubeTv) await DispatchCdpKeyAsync("ArrowRight", 39);
                    else await ExecAsync("window.__smartTvPlayer && window.__smartTvPlayer.forward();");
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
        }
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

    private const string FallbackTvPolishJs = @"
(function(){if(window.__smartTvPolish)return;try{Object.defineProperty(document,'hidden',{get:()=>false,configurable:true});Object.defineProperty(document,'visibilityState',{get:()=>'visible',configurable:true});}catch(_){}const id='smarttv-polish-style';function inj(){if(document.getElementById(id))return;const s=document.createElement('style');s.id=id;s.textContent='html,body{scrollbar-width:none!important;-ms-overflow-style:none!important;}::-webkit-scrollbar{display:none!important;width:0!important;height:0!important;}html.smarttv-cursor-hidden,html.smarttv-cursor-hidden *{cursor:none!important;}';(document.head||document.documentElement).appendChild(s);}if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',inj,{once:true});else inj();window.__smartTvPolish={setCursorHidden(h){inj();document.documentElement.classList.toggle('smarttv-cursor-hidden',!!h);}};})();";

    private const string FallbackPlayerHooksJs = @"
(function(){if(window.__smartTvPlayer)return;function fv(){const vs=Array.from(document.querySelectorAll('video'));if(!vs.length)return null;return vs.sort((a,b)=>((!b.paused?1e6:0)+b.clientWidth*b.clientHeight)-((!a.paused?1e6:0)+a.clientWidth*a.clientHeight))[0];}function playPause(){const v=fv();if(v){if(v.paused)v.play().catch(()=>{});else v.pause();return true;}document.dispatchEvent(new KeyboardEvent('keydown',{key:' ',code:'Space',keyCode:32,bubbles:true}));return true;}function seek(d){const v=fv();if(v&&Number.isFinite(v.currentTime)){v.currentTime=Math.max(0,Math.min(Number.isFinite(v.duration)?v.duration:Infinity,v.currentTime+d));return true;}return false;}window.__smartTvPlayer={playPause,rewind:()=>seek(-10),forward:()=>seek(10)};})();";

    private const string FallbackSpatialNavJs = @"
(function(){if(window.__smartTvSpatialNav)return;const FC='smarttv-dpad-focus',SID='smarttv-spatial-nav-style';let cur=null;function inj(){if(document.getElementById(SID))return;const s=document.createElement('style');s.id=SID;s.textContent='.'+FC+'{outline:3.5px solid #38BDF8!important;outline-offset:3px!important;box-shadow:0 0 0 6px rgba(56,189,248,.4),0 0 26px rgba(56,189,248,.75)!important;border-radius:10px!important;z-index:99999!important;}';(document.head||document.documentElement).appendChild(s);}function vis(e){if(!e||!e.isConnected)return false;const st=getComputedStyle(e);if(st.display==='none'||st.visibility==='hidden'||parseFloat(st.opacity)===0||st.pointerEvents==='none')return false;const r=e.getBoundingClientRect();return r.width>=20&&r.height>=20&&r.bottom>=-120&&r.top<=innerHeight+200&&r.right>0&&r.left<innerWidth;}function scope(){const ms=Array.from(document.querySelectorAll('[role=dialog],[aria-modal=true],.previewModal--container,.detail-modal,[class*=Modal][class*=open]')).filter(m=>{const st=getComputedStyle(m);if(st.display==='none'||st.visibility==='hidden'||parseFloat(st.opacity)===0)return false;const r=m.getBoundingClientRect();return r.width>200&&r.height>150;});return ms.length?ms[ms.length-1]:document;}function all(){const sc=scope();return Array.from(sc.querySelectorAll('a[href],button:not([disabled]),input:not([disabled]):not([type=hidden]),textarea:not([disabled]),[role=button],[role=link],[tabindex]:not([tabindex=""-1""])')).filter(vis);}function setF(e){if(!e)return;if(cur&&cur!==e)cur.classList.remove(FC);cur=e;inj();cur.classList.add(FC);try{cur.focus({preventScroll:true});}catch(_){}try{cur.scrollIntoView({behavior:'smooth',block:'nearest',inline:'nearest'});}catch(_){}}function ensure(){const sc=scope();if(cur&&vis(cur)&&(sc===document||sc.contains(cur)))return cur;const c=all();if(!c.length)return null;const pri=c.find(e=>/assistir|play|reproduzir|continuar/i.test((e.innerText||e.getAttribute('aria-label')||'')));setF(pri||c[0]);return pri||c[0];}function move(dir){const c=ensure();if(!c)return false;const cr=c.getBoundingClientRect(),cx=cr.left+cr.width/2,cy=cr.top+cr.height/2;let best=null,bs=Infinity;for(const e of all()){if(e===c)continue;const r=e.getBoundingClientRect(),dx=r.left+r.width/2-cx,dy=r.top+r.height/2-cy;let p=0,s=0;if(dir==='UP'){if(dy>=-10)continue;p=-dy;s=Math.abs(dx);}else if(dir==='DOWN'){if(dy<=10)continue;p=dy;s=Math.abs(dx);}else if(dir==='LEFT'){if(dx>=-10||Math.abs(dy)>Math.max(cr.height,r.height)*1.6)continue;p=-dx;s=Math.abs(dy);}else if(dir==='RIGHT'){if(dx<=10||Math.abs(dy)>Math.max(cr.height,r.height)*1.6)continue;p=dx;s=Math.abs(dy);}const sc=p+s*4.0;if(sc<bs){bs=sc;best=e;}}if(best){setF(best);return true;}const scRoot=scope();if(scRoot===document){if(dir==='DOWN')window.scrollBy({top:innerHeight*0.35,behavior:'smooth'});if(dir==='UP')window.scrollBy({top:-innerHeight*0.35,behavior:'smooth'});}else{if(dir==='DOWN')scRoot.scrollBy({top:220,behavior:'smooth'});if(dir==='UP')scRoot.scrollBy({top:-220,behavior:'smooth'});}return false;}function ok(){const e=ensure();if(!e)return false;e.click();setTimeout(()=>ensure(),350);return true;}function back(){const sc=scope();if(sc!==document){const closeBtn=sc.querySelector('button[aria-label*=close i],button[aria-label*=fechar i],.previewModal-close,[data-uia=previewModal-closebtn]');if(closeBtn){closeBtn.click();setTimeout(()=>ensure(),300);return true;}}document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',code:'Escape',keyCode:27,bubbles:true}));if(history.length>1){history.back();return true;}return false;}function inputText(t){const a=document.activeElement;if(a&&(a.tagName==='INPUT'||a.tagName==='TEXTAREA')){a.value=(a.value||'')+t;a.dispatchEvent(new Event('input',{bubbles:true}));return true;}return false;}function backspace(){const a=document.activeElement;if(a&&(a.tagName==='INPUT'||a.tagName==='TEXTAREA')){a.value=(a.value||'').slice(0,-1);a.dispatchEvent(new Event('input',{bubbles:true}));return true;}return false;}function enter(){return ok();}window.__smartTvSpatialNav={move,ok,back,inputText,backspace,enter,ensureFocus:ensure};})();";
}
