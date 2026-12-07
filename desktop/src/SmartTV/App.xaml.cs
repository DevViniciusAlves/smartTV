using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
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
    public InputLockService InputLockService { get; private set; } = null!;
    public PairingService PairingService { get; private set; } = null!;
    public UpdateService UpdateService { get; private set; } = null!;
    public TrayStartupService TrayService { get; private set; } = null!;
    public bool WasJustUpdated { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        UpdateService.CleanupOldBinaryIfPresent(e.Args);
        WasJustUpdated = e.Args.Any(a => string.Equals(a, "--updated", StringComparison.OrdinalIgnoreCase));
        bool startInBackground = e.Args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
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
        InputLockService = new InputLockService();
        PairingService = new PairingService();
        UpdateService = new UpdateService();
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
            return;
        }

        ShowOrCreateMainWindow();
    }

    private void ShowOrCreateMainWindow()
    {
        if (_mainWindow == null)
        {
            _mainWindow = new MainWindow(
                Storage,
                VolumeService,
                InputLockService,
                PairingService,
                UpdateService,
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
        try { _signalCts?.Cancel(); } catch { }
        try { _showWindowEvent?.Dispose(); } catch { }
        try { TrayService?.Dispose(); } catch { }
        try { InputLockService?.Dispose(); } catch { }
        try { VolumeService?.Dispose(); } catch { }
        try { UpdateService?.Dispose(); } catch { }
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
