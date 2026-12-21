using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using SmartTV.Core.Models;
using SmartTV.Core.Storage;
using SmartTV.Services;
using SmartTV.Views;

namespace SmartTV;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "Global\\SmartTV_Desktop_SingleInstance_v1";
    private const string ShowWindowEventName = "Global\\SmartTV_Desktop_ShowWindow_v1";
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showWindowEvent;
    private CancellationTokenSource? _signalCts;
    private MainWindow? _mainWindow;

    public LocalStorageService Storage { get; private set; } = null!;
    public VolumeService VolumeService { get; private set; } = null!;
    public BrightnessService BrightnessService { get; private set; } = null!;
    private System.Threading.Timer? _brightnessSaveTimer;
    public InputLockService InputLockService { get; private set; } = null!;
    public PairingService PairingService { get; private set; } = null!;
    public UpdateService UpdateService { get; private set; } = null!;
    public RemoteRelayClient RelayClient { get; private set; } = null!;
    private readonly AudioOutputService _audioOutputService = new();
    public TrayStartupService TrayService { get; private set; } = null!;
    public bool WasJustUpdated { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        UpdateService.CleanupOldBinaryIfPresent(e.Args);
        bool isUpdatedLaunch = e.Args.Any(a => string.Equals(a, "--updated", StringComparison.OrdinalIgnoreCase));
        WasJustUpdated = isUpdatedLaunch;
        bool startInBackground = e.Args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));

        bool createdNew = false;
        int mutexAttempts = isUpdatedLaunch ? 25 : 1;
        for (int i = 0; i < mutexAttempts; i++)
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out createdNew);
            if (createdNew) break;
            if (i < mutexAttempts - 1)
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
                Thread.Sleep(200);
            }
        }

        if (!createdNew)
        {
            // Signal the already-running background/tray instance to open its window immediately
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ShowWindowEventName);
                existingEvent.Set();
            }
            catch { }
            Shutdown(0);
            return;
        }

        Storage = new LocalStorageService();
        TrayStartupService.ApplyStartupRegistration(Storage.Settings.StartWithWindows);

        VolumeService = new VolumeService();
        BrightnessService = new BrightnessService(
            Storage.Settings.Brightness,
            Storage.Settings.MonitorIndex,
            Storage.Settings.MonitorBrightness);
        BrightnessService.BrightnessChanged += OnBrightnessChanged;
        BrightnessService.MonitorsChanged += OnMonitorsChangedForRelay;
        _ = Task.Run(() => BrightnessService.Initialize());
        InputLockService = new InputLockService();
        PairingService = new PairingService();
        UpdateService = new UpdateService();
        RelayClient = new RemoteRelayClient(Storage, BuildStateSnapshotForRelay);
        RelayClient.CommandReceived += OnBackgroundRelayCommand;
        VolumeService.VolumeChanged += OnBackgroundVolumeChanged;
        _ = RelayClient.StartAsync();
        TrayService = new TrayStartupService();

        TrayService.InitializeTrayIcon(
            onOpen: () => Dispatcher.BeginInvoke(ShowOrCreateMainWindow),
            onExit: () => Dispatcher.BeginInvoke(() => Shutdown(0)));

        _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
        _signalCts = new CancellationTokenSource();
        var ct = _signalCts.Token;
        _ = Task.Run(() =>
        {
            while (!ct.IsCancellationRequested)
            {
                if (_showWindowEvent.WaitOne(500))
                {
                    Dispatcher.BeginInvoke(ShowOrCreateMainWindow);
                }
            }
        }, ct);

        if (startInBackground)
        {
            // Ultra-lightweight mode: do NOT instantiate MainWindow or WebView2 until user opens SmartTV!
            TrayStartupService.TrimWorkingSet();
            StartPeriodicAutoUpdateLoop(ct);
            return;
        }

        ShowOrCreateMainWindow();
        StartPeriodicAutoUpdateLoop(ct);
    }

    private int _autoUpdateInProgress;

    private void StartPeriodicAutoUpdateLoop(CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            // Wait briefly after boot, then check immediately and every 30 minutes
            try { await Task.Delay(TimeSpan.FromSeconds(4), ct); } catch { return; }

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    if (Interlocked.CompareExchange(ref _autoUpdateInProgress, 1, 0) == 0)
                    {
                        try
                        {
                            var update = await UpdateService.CheckForUpdatesAsync(ct);
                            if (update is not null)
                            {
                                if (_mainWindow is null)
                                {
                                    // Running silently in tray/background -> auto-update silently!
                                    bool applied = await UpdateService.DownloadAndApplyUpdateAsync(
                                        update,
                                        progress: null,
                                        ct: ct,
                                        extraLaunchArgs: "--background");
                                    if (applied)
                                    {
                                        await Dispatcher.InvokeAsync(() => Shutdown(0));
                                        return;
                                    }
                                }
                                else
                                {
                                    await Dispatcher.InvokeAsync(() => _mainWindow?.HandleAutomaticUpdateAsync(update));
                                }
                            }
                        }
                        finally
                        {
                            Interlocked.Exchange(ref _autoUpdateInProgress, 0);
                        }
                    }
                }
                catch
                {
                    // Never crash or interrupt the user on background update check errors
                }

                try { await Task.Delay(TimeSpan.FromMinutes(30), ct); } catch { return; }
            }
        }, ct);
    }

    private TvStateSnapshot BuildStateSnapshotForRelay()
    {
        if (_mainWindow != null)
            return _mainWindow.BuildStateSnapshot();

        return new TvStateSnapshot
        {
            Volume = VolumeService.Volume,
            Brightness = BrightnessService.Brightness,
            Monitors = BrightnessService.Monitors.Select(m => new MonitorStateSnapshot
            {
                Index = m.Index,
                Name = m.Name,
                IsPrimary = m.IsPrimary,
                Brightness = BrightnessService.GetMonitorBrightness(m.Index),
            }).ToList(),
            SelectedMonitorIndex = BrightnessService.SelectedMonitorIndex,
            Muted = VolumeService.IsMuted,
            ActiveStream = null,
            CurrentView = "home",
            InputLocked = InputLockService.IsLocked,
            TvName = Storage.Settings.TvName,
            AppVersion = UpdateService.CurrentVersionString,
            ShutdownTimerMinutes = Storage.Settings.ShutdownTimerMinutes
        };
    }

    private void OnBackgroundVolumeChanged(int volume, bool muted)
    {
        if (_mainWindow != null) return;
        _ = RelayClient.SendStateAsync(BuildStateSnapshotForRelay());
    }

    // Persists the brightness (debounced, since the phone slider fires many
    // values) and, with no window open, also syncs it to connected phones.
    // With a window open, MainWindow's own handler syncs the state.
    private void OnBrightnessChanged(int monitorIndex, int brightness, bool usingOverlayFallback)
    {
        var previous = Interlocked.Exchange(ref _brightnessSaveTimer, null);
        previous?.Dispose();
        _brightnessSaveTimer = new System.Threading.Timer(_ =>
        {
            try
            {
                Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        Storage.Settings.Brightness = BrightnessService.Brightness;
                        Storage.Settings.MonitorBrightness =
                            new System.Collections.Generic.Dictionary<int, int>(BrightnessService.BrightnessByMonitor);
                        Storage.Settings.MonitorIndex = BrightnessService.SelectedMonitorIndex;
                        Storage.SaveSettings();
                    }
                    catch { }
                });
            }
            catch { }
        }, null, TimeSpan.FromMilliseconds(700), Timeout.InfiniteTimeSpan);

        if (_mainWindow != null) return;
        _ = RelayClient.SendStateAsync(BuildStateSnapshotForRelay());
    }

    private void OnMonitorsChangedForRelay()
    {
        if (_mainWindow != null) return;
        _ = RelayClient.SendStateAsync(BuildStateSnapshotForRelay());
    }

    // Handles remote commands with no window open (tray/background after
    // boot): the services that work headless (volume, brightness, audio,
    // mouse) run directly; anything that needs the window wakes it and is
    // replayed through MainWindow. When the window exists, MainWindow is
    // the sole handler and this returns immediately.
    private void OnBackgroundRelayCommand(object? sender, RemoteCommandEventArgs args)
    {
        if (_mainWindow != null) return;

        var action = args.Action.ToUpperInvariant();

        switch (action)
        {
            case "VOL_UP":
                VolumeService.VolumeUp(Storage.Settings.VolumeStep);
                return;
            case "VOL_DOWN":
                VolumeService.VolumeDown(Storage.Settings.VolumeStep);
                return;
            case "MUTE":
                VolumeService.ToggleMute();
                return;
            case "SET_VOLUME":
                if (args.GetPayloadInt("volume") is int vol)
                {
                    VolumeService.SetVolume(vol);
                }
                return;
            case "SET_BRIGHTNESS":
                if (args.GetPayloadInt("brightness") is int brightness)
                {
                    int monitorIndex = args.GetPayloadInt("monitorIndex")
                        ?? BrightnessService.SelectedMonitorIndex;
                    BrightnessService.SetBrightness(monitorIndex, brightness);
                }
                return;
            case "SET_MONITOR":
                if (args.GetPayloadInt("monitorIndex") is int selectedIndex)
                {
                    BrightnessService.SelectMonitor(selectedIndex);
                }
                return;
            case "LIST_AUDIO_OUTPUTS":
                _ = Task.Run(async () =>
                {
                    var outputs = _audioOutputService.ListOutputs();
                    await RelayClient.SendStatePatchAsync(new
                    {
                        audioOutputs = outputs.Select(o => new
                        {
                            id = o.Id,
                            name = o.Name,
                            isDefault = o.IsDefault
                        }).ToArray()
                    });
                });
                return;
            case "SET_AUDIO_OUTPUT":
                string? deviceId = args.GetPayloadString("deviceId");
                if (!string.IsNullOrWhiteSpace(deviceId))
                {
                    _ = Task.Run(async () =>
                    {
                        if (_audioOutputService.SetDefaultOutput(deviceId))
                        {
                            var current = _audioOutputService.GetDefaultOutput();
                            string name = current?.Name ?? "Saída alterada";
                            await RelayClient.SendFeedbackAsync("success", "Saída alterada: " + name);
                        }
                    });
                }
                return;
            case "MOUSE_MOVE":
                MouseControlService.MoveRelative(args.GetPayloadInt("dx") ?? 0, args.GetPayloadInt("dy") ?? 0);
                return;
            case "MOUSE_CLICK":
                MouseControlService.Click(args.GetPayloadString("button"));
                return;
            case "SHOW_WINDOW":
                Dispatcher.BeginInvoke(ShowOrCreateMainWindow);
                return;
            case "EXIT_APP":
                // Unlock input before shutting down, especially in background mode
                InputLockService.Unlock("Desligando o PC");
                Dispatcher.BeginInvoke(() => Shutdown(0));
                return;
            case "OPEN_STREAM":
                var streamId = args.GetPayloadString("streamId") ?? args.GetPayloadString("id");
                var profile = StreamProfile.GetById(streamId);
                if (profile != null)
                {
                    // Wake the window AND actually open the stream — creating
                    // the window alone left the user on the home screen.
                    WakeWindowAndReplay(args);
                }
                return;
            default:
                // Everything else (HOME, PLAY_PAUSE, MENU, SHUTDOWN_PC,
                // navigation, text input, updates...) needs the window/WebView:
                // wake it and replay the command through the normal handler
                // instead of silently dropping it in background mode.
                WakeWindowAndReplay(args);
                return;
        }
    }

    /// <summary>
    /// Background-mode fallback: creates/shows the main window on the UI
    /// thread, then replays the remote command through MainWindow's regular
    /// handler so tray mode behaves exactly like an open window.
    /// </summary>
    private void WakeWindowAndReplay(RemoteCommandEventArgs args)
    {
        Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                ShowOrCreateMainWindow();
                if (_mainWindow != null)
                {
                    await _mainWindow.HandleRemoteCommandAsync(args);
                }
            }
            catch
            {
                // Never crash UI on transient remote command error
            }
        });
    }

    private void ShowOrCreateMainWindow()
    {
        if (_mainWindow == null)
        {
            _mainWindow = new MainWindow(
                Storage,
                VolumeService,
                BrightnessService,
                InputLockService,
                PairingService,
                UpdateService,
                RelayClient,
                WasJustUpdated);

            _mainWindow.Closed += (_, _) =>
            {
                _mainWindow = null;
                Shutdown(0);
            };

            MainWindow = _mainWindow;
            _mainWindow.Show();
        }
        else
        {
            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Maximized;
            }
            _mainWindow.Show();
            _mainWindow.Activate();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _brightnessSaveTimer?.Dispose(); } catch { }
        try { _signalCts?.Cancel(); } catch { }
        try { _showWindowEvent?.Dispose(); } catch { }
        try { TrayService?.Dispose(); } catch { }
        try { InputLockService?.Dispose(); } catch { }
        try { VolumeService?.Dispose(); } catch { }
        try { UpdateService?.Dispose(); } catch { }
        try { RelayClient?.Dispose(); } catch { }
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
        catch { }

        base.OnExit(e);
        Environment.Exit(0);
    }
}