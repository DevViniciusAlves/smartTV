using System;
using System.Linq;
using System.Threading;
using System.Windows;
using SmartTV.Core.Storage;
using SmartTV.Services;
using SmartTV.Views;

namespace SmartTV;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "Global\\SmartTV_Desktop_SingleInstance_v1";
    private Mutex? _singleInstanceMutex;

    public LocalStorageService Storage { get; private set; } = null!;
    public VolumeService VolumeService { get; private set; } = null!;
    public InputLockService InputLockService { get; private set; } = null!;
    public PairingService PairingService { get; private set; } = null!;
    public UpdateService UpdateService { get; private set; } = null!;
    public bool WasJustUpdated { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        UpdateService.CleanupOldBinaryIfPresent(e.Args);
        WasJustUpdated = e.Args.Any(a => string.Equals(a, "--updated", StringComparison.OrdinalIgnoreCase));

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("O SmartTV já está em execução.", "SmartTV", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        Storage = new LocalStorageService();
        VolumeService = new VolumeService();
        InputLockService = new InputLockService();
        PairingService = new PairingService();
        UpdateService = new UpdateService();

        var mainWindow = new MainWindow(
            Storage,
            VolumeService,
            InputLockService,
            PairingService,
            UpdateService,
            WasJustUpdated);

        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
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
    }
}
