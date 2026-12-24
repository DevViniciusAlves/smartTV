using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SmartTV.Core.Models;
using SmartTV.Core.Storage;
using SmartTV.Services;

namespace SmartTV.Views;

public partial class MainWindow : Window
{
    private readonly LocalStorageService _storage;
    private readonly VolumeService _volumeService;
    private readonly BrightnessService _brightnessService;
    private readonly AudioOutputService _audioOutputService = new();
    private readonly InputLockService _inputLockService;
    private readonly PairingService _pairingService;
    private readonly UpdateService _updateService;
    private readonly RemoteRelayClient _relayClient;
    private readonly bool _wasJustUpdated;

    private readonly HudOverlayWindow _hud;
    private readonly List<BrightnessDimWindow> _dimWindows = new();
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _playerStateTimer;
    private readonly List<Button> _streamButtons = new();

    private StreamProfile? _activeStream;
    private string _currentView = "home";
    private UpdateInfo? _pendingUpdate;
    private string? _pendingRemovePhoneId;
    private bool _isShuttingDown;
    private bool _isApplyingUpdate;
    private bool _playerActive;
    /// Quando a gaveta do touchpad do celular está aberta, forçamos o cursor a
    /// ficar visível na TV mesmo com o input do PC travado pelo controle remoto.
    private bool _touchpadCursorForcedVisible;

    public MainWindow(
        LocalStorageService storage,
        VolumeService volumeService,
        BrightnessService brightnessService,
        InputLockService inputLockService,
        PairingService pairingService,
        UpdateService updateService,
        RemoteRelayClient relayClient,
        bool wasJustUpdated)
    {
        InitializeComponent();

        _storage = storage;
        _volumeService = volumeService;
        _brightnessService = brightnessService;
        _inputLockService = inputLockService;
        _pairingService = pairingService;
        _updateService = updateService;
        _wasJustUpdated = wasJustUpdated;

        _relayClient = relayClient;
        _hud = new HudOverlayWindow();

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => ClockText.Text = DateTime.Now.ToString("HH:mm");

        _playerStateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _playerStateTimer.Tick += async (_, _) => await PollPlayerActiveStateAsync();

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        LocationChanged += (_, _) => _hud.SyncBounds(this);
        SizeChanged += (_, _) => _hud.SyncBounds(this);
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) _hud.Hide();
            else { _hud.Show(); _hud.SyncBounds(this); }
        };

        BuildStreamingCards();
        WireServiceEvents();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ClockText.Text = DateTime.Now.ToString("HH:mm");
        _clockTimer.Start();

        HeroVersionText.Text = $"v{UpdateService.CurrentVersionString}";
        CurrentVersionLabel.Text = $"Versão atual: v{UpdateService.CurrentVersionString}";

        var hwnd = new WindowInteropHelper(this).Handle;
        _inputLockService.SetTargetWindow(hwnd);

        _hud.Owner = this;
        _hud.SyncBounds(this);
        _hud.Show();
        RebuildDimWindows();

        SplashStatusText.Text = "Iniciando SmartTV...";
        await Task.Delay(350);

        SplashStatusText.Text = "Carregando interface...";
        await Task.Delay(250);

        SplashOverlay.Visibility = Visibility.Collapsed;

        if (_streamButtons.Count > 0)
        {
            _streamButtons[0].Focus();
        }

        if (_wasJustUpdated)
        {
            Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Maximized;
            Activate();
            Topmost = true;
            Topmost = false;
            _hud.ShowToast($"Atualizado para v{UpdateService.CurrentVersionString}!", "success");
        }

        // Conecta ao servidor em segundo plano (sem travar a tela inicial)
        _ = Task.Run(async () =>
        {
            try
            {
                await _relayClient.StartAsync();
            }
            catch
            {
                // Status j? refletido na barra superior
            }
        });

        // Verificação automática de atualização é gerenciada pelo loop do App.xaml.cs
    }

    private async Task PollPlayerActiveStateAsync()
    {
        if (_currentView != "stream")
        {
            if (_playerActive)
            {
                _playerActive = false;
                _ = _relayClient.SendStatePatchAsync(new { playerActive = false });
            }
            return;
        }

        bool active = await WebViewHost.IsPlayerActiveAsyncSafe();
        if (active != _playerActive)
        {
            _playerActive = active;
            _ = _relayClient.SendStatePatchAsync(new { playerActive = active });
        }
    }

    internal async Task HandleAutomaticUpdateAsync(UpdateInfo update)
    {
        if (_isApplyingUpdate || _isShuttingDown) return;

        _pendingUpdate = update;
        UpdateStatusText.Text = $"Nova versão disponível: v{update.Version}!\n{update.EffectiveReleaseNotes}";
        BtnApplyUpdate.Visibility = Visibility.Visible;

        // If user is currently watching a video, do not interrupt playback; notify gently instead.
        if (_currentView == "stream" && _playerActive)
        {
            _hud.ShowToast($"Atualização v{update.Version} disponível. Volte ao Início para atualizar automaticamente.", "info");
            return;
        }

        // Auto-download and apply update seamlessly!
        _isApplyingUpdate = true;
        try
        {
            _hud.ShowToast($"Atualizando SmartTV para v{update.Version}...", "info");
            _hud.ShowTransition($"Atualizando para v{update.Version}...", "Baixando nova versão...");

            var progress = new Progress<UpdateProgress>(p =>
            {
                Dispatcher.Invoke(() =>
                {
                    UpdateStatusText.Text = p.StatusMessage;
                    UpdateProgressBar.Value = p.Percentage;
                    UpdateProgressPercentText.Text = $"{p.Percentage:0}%";
                });
            });

            bool applied = await _updateService.DownloadAndApplyUpdateAsync(update, progress);
            if (applied)
            {
                _hud.ShowTransition($"SmartTV v{update.Version} pronto!", "Reiniciando aplicativo...");
                await Task.Delay(150);
                Environment.Exit(0);
            }
        }
        catch (Exception ex)
        {
            _hud.HideTransition();
            _hud.ShowToast($"Falha na atualização automática: {ex.Message}", "error");
        }
        finally
        {
            _isApplyingUpdate = false;
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _clockTimer.Stop();
        _playerStateTimer.Stop();
        _inputLockService.Unlock("Encerrando aplicativo");
        try { _hud.Close(); } catch { }
        CloseDimWindows();
        try { WebViewHost.Dispose(); } catch { }
        _ = Task.Run(() => { try { _relayClient.Dispose(); } catch { } });
    }

    private void BuildStreamingCards()
    {
        StreamsGrid.Children.Clear();
        _streamButtons.Clear();

        foreach (var profile in StreamProfile.All)
        {
            var logoTile = BuildBrandLogoTile(profile);

            var stack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            stack.Children.Add(logoTile);
            stack.Children.Add(new TextBlock
            {
                Text = profile.Name,
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Margin = new Thickness(4, 16, 0, 0)
            });
            stack.Children.Add(new TextBlock
            {
                Text = profile.Subtitle,
                FontSize = 13,
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                Margin = new Thickness(4, 3, 0, 0)
            });

            var btn = new Button
            {
                Style = (Style)FindResource("StreamCardButtonStyle"),
                Margin = new Thickness(8, 0, 8, 0),
                Content = stack,
                Tag = profile
            };

            void ApplyStreamPreview()
            {
                var c = (Color)ColorConverter.ConvertFromString(profile.AccentColor);
                HeroAmbientColorStop.Color = Color.FromArgb(0xB8, c.R, c.G, c.B);
                HeroServiceTag.Text = $"{profile.Name} • {profile.Subtitle}";
                HeroTitleText.Text = profile.Name;
                HeroSubtitleText.Text = profile.Id switch
                {
                    "youtube" => "Assista vídeos, lives e canais no Modo TV otimizado para controle remoto.",
                    "netflix" => "Séries originais, filmes premiados e documentários dentro do SmartTV.",
                    "prime" => "Amazon Originals, filmes, esportes ao vivo e canais em alta definição.",
                    "disney" => "Clássicos Disney, Pixar, Marvel, Star Wars e National Geographic.",
                    _ => "Séries HBO, filmes da Warner Bros. e estreias exclusivas na sua TV."
                };
            }

            btn.GotFocus += (_, _) => ApplyStreamPreview();
            btn.MouseEnter += (_, _) => ApplyStreamPreview();

            btn.Click += async (_, _) => await OpenStreamAsync(profile);
            StreamsGrid.Children.Add(btn);
            _streamButtons.Add(btn);
        }
    }

    private static UIElement BuildBrandLogoTile(StreamProfile profile)
    {
        switch (profile.Id)
        {
            case "youtube":
            {
                var playIcon = new Border
                {
                    Width = 42,
                    Height = 30,
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(Color.FromRgb(255, 0, 0)),
                    Margin = new Thickness(0, 0, 8, 0),
                    Child = new System.Windows.Shapes.Path
                    {
                        Data = Geometry.Parse("M 0,0 L 12,7 L 0,14 Z"),
                        Fill = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(3, 0, 0, 0)
                    }
                };
                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(playIcon);
                row.Children.Add(new TextBlock
                {
                    Text = "YouTube",
                    FontSize = 24,
                    FontWeight = FontWeights.Black,
                    Foreground = new SolidColorBrush(Color.FromRgb(18, 18, 18)),
                    VerticalAlignment = VerticalAlignment.Center
                });
                return new Border
                {
                    Height = 112,
                    CornerRadius = new CornerRadius(14),
                    Background = Brushes.White,
                    Child = row
                };
            }

            case "netflix":
            {
                return new Border
                {
                    Height = 112,
                    CornerRadius = new CornerRadius(14),
                    Background = Brushes.White,
                    Child = new TextBlock
                    {
                        Text = "NETFLIX",
                        FontSize = 32,
                        FontWeight = FontWeights.Black,
                        Foreground = new SolidColorBrush(Color.FromRgb(229, 9, 20)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
            }

            case "prime":
            {
                var sp = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                sp.Children.Add(new TextBlock
                {
                    Text = "prime video",
                    FontSize = 24,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                sp.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 0,0 Q 34,14 68,0"),
                    Stroke = Brushes.White,
                    StrokeThickness = 3.2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                return new Border
                {
                    Height = 112,
                    CornerRadius = new CornerRadius(14),
                    Background = new LinearGradientBrush(
                        Color.FromRgb(0, 168, 225),
                        Color.FromRgb(0, 122, 184),
                        90),
                    Child = sp
                };
            }

            case "disney":
            {
                var sp = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                sp.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 0,14 Q 36,-8 72,10"),
                    Stroke = new SolidColorBrush(Color.FromRgb(125, 211, 252)),
                    StrokeThickness = 2.6,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, -2)
                });
                sp.Children.Add(new TextBlock
                {
                    Text = "Disney+",
                    FontSize = 30,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                return new Border
                {
                    Height = 112,
                    CornerRadius = new CornerRadius(14),
                    Background = new LinearGradientBrush(
                        Color.FromRgb(10, 29, 86),
                        Color.FromRgb(17, 60, 207),
                        45),
                    Child = sp
                };
            }

            case "kick":
            {
                var kickMark = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M1.333 0h8v5.333H12V2.667h2.667V0h8v8H20v2.667h-2.667v2.666H20V16h2.667v8h-8v-2.667H12v-2.666H9.333V24h-8Z"),
                    Fill = Brushes.Black,
                    Stretch = Stretch.Uniform
                };
                return new Border
                {
                    Height = 112,
                    CornerRadius = new CornerRadius(14),
                    Background = new SolidColorBrush(Color.FromRgb(83, 252, 24)),
                    Child = new Viewbox
                    {
                        Width = 64,
                        Height = 64,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = kickMark
                    }
                };
            }

            default: // max
            {
                return new Border
                {
                    Height = 112,
                    CornerRadius = new CornerRadius(14),
                    Background = new LinearGradientBrush(
                        Color.FromRgb(0, 17, 77),
                        Color.FromRgb(0, 43, 231),
                        45),
                    Child = new TextBlock
                    {
                        Text = "max",
                        FontSize = 38,
                        FontWeight = FontWeights.Black,
                        Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
            }
        }
    }

    private void WireServiceEvents()
    {
        _relayClient.StatusChanged += status => Dispatcher.Invoke(() => UpdateConnectionPill(status));

        _relayClient.PairCodeReceived += (code, _) => Dispatcher.Invoke(() =>
        {
            string formatted = code.Length == 6
                ? $"{code[0]} {code[1]} {code[2]}   {code[3]} {code[4]} {code[5]}"
                : code;
            PairCodeText.Text = formatted;

            string url = _pairingService.BuildPairingUrl(_storage.Settings.RemoteWebBaseUrl, code);
            PairUrlText.Text = url;
            try
            {
                QrCodeImage.Source = _pairingService.GenerateQrCodeBitmap(_storage.Settings.RemoteWebBaseUrl, code);
            }
            catch
            {
                // Ignore QR rendering failure
            }
        });

        _relayClient.PairedDevicesChanged += devices => Dispatcher.Invoke(() =>
        {
            RefreshPairedDevicesUI(devices);
            if (devices.Count > 0 && _storage.Settings.AutoLockInputOnRemote && !_inputLockService.IsLocked)
            {
                _inputLockService.Lock("Modo Controle Ativo — Mouse e teclado desativados");
            }
        });

        _relayClient.FeedbackRaised += (kind, msg) => Dispatcher.Invoke(() =>
        {
            _hud.ShowToast(msg, kind);
        });

        _relayClient.CommandReceived += (_, args) => Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                await HandleRemoteCommandAsync(args);
            }
            catch
            {
                // Never crash UI on transient remote command error
            }
        });

        _volumeService.VolumeChanged += (vol, muted) => Dispatcher.Invoke(() =>
        {
            _hud.ShowVolume(vol, muted);
            _ = _relayClient.SendStateAsync(BuildStateSnapshot());
        });

        _brightnessService.BrightnessChanged += (monitorIndex, brightness, usingOverlay) => Dispatcher.Invoke(() =>
        {
            ApplyDimForMonitor(monitorIndex, brightness, usingOverlay);
            if (monitorIndex == _brightnessService.SelectedMonitorIndex)
            {
                _hud.ShowBrightness(brightness);
            }
            _ = _relayClient.SendStateAsync(BuildStateSnapshot());
        });

        _brightnessService.MonitorsChanged += () => Dispatcher.Invoke(() =>
        {
            RebuildDimWindows();
            _ = _relayClient.SendStateAsync(BuildStateSnapshot());
        });

        _inputLockService.LockStateChanged += (locked, reason) => Dispatcher.Invoke(() =>
        {
            LockIndicatorText.Text = locked ? "Modo Controle Ativo (Mouse/Teclado bloqueados)" : "";
            _hud.ShowToast(locked ? "Modo Controle Ativo — Mouse e teclado desativados" : reason, locked ? "info" : "success");
            ApplyCursorOverride();
            _ = _relayClient.SendStateAsync(BuildStateSnapshot());
        });

        WebViewHost.NavigationCompleted += _ => Dispatcher.Invoke(() =>
        {
            _hud.HideTransition();
        });

        WebViewHost.ShortcutRequested += shortcut => Dispatcher.Invoke(() =>
        {
            if (shortcut == "QUICK_MENU")
            {
                _hud.ToggleQuickMenu(_activeStream?.Name ?? "SmartTV");
            }
            else if (shortcut == "TOGGLE_FULLSCREEN")
            {
                ToggleFullscreen();
            }
            else if (shortcut == "HOME")
            {
                _ = ReturnToHomeAsync();
            }
        });

        _hud.QuickMenuAction += action => Dispatcher.Invoke(() =>
        {
            if (action == "HOME")
            {
                _ = ReturnToHomeAsync();
            }
            else if (action == "CONNECTION")
            {
                _ = ReturnToHomeAsync();
                OpenConnectionModal();
            }
            else if (action == "EXIT")
            {
                _ = ShutdownGracefullyAsync();
            }
            else if (action == "CLOSE")
            {
                Activate();
                if (_currentView == "stream")
                {
                    WebViewHost.Focus();
                }
            }
        });
    }

    // ---- Per-monitor dim windows (one per display, rebuilt on display changes) ----

    private void RebuildDimWindows()
    {
        CloseDimWindows();

        var monitors = _brightnessService.Monitors;
        for (int i = 0; i < monitors.Count; i++)
        {
            _dimWindows.Add(new BrightnessDimWindow());
        }

        RefreshDimWindows();
    }

    private void RefreshDimWindows()
    {
        var monitors = _brightnessService.Monitors;
        for (int i = 0; i < monitors.Count && i < _dimWindows.Count; i++)
        {
            ApplyDimForMonitor(i, _brightnessService.GetMonitorBrightness(i), _brightnessService.IsMonitorUsingOverlay(i));
        }
    }

    private void ApplyDimForMonitor(int monitorIndex, int brightness, bool usingOverlay)
    {
        if (monitorIndex < 0 || monitorIndex >= _dimWindows.Count)
            return;

        var monitors = _brightnessService.Monitors;
        if (monitorIndex >= monitors.Count)
            return;

        var b = monitors[monitorIndex].Bounds;
        _dimWindows[monitorIndex].Apply(new Rect(b.X, b.Y, b.Width, b.Height), brightness, usingOverlay);
    }

    private void CloseDimWindows()
    {
        foreach (var dimWindow in _dimWindows)
        {
            try { dimWindow.Close(); } catch { }
        }
        _dimWindows.Clear();
    }

    internal TvStateSnapshot BuildStateSnapshot()
    {
        return new TvStateSnapshot
        {
            Volume = _volumeService.Volume,
            Brightness = _brightnessService.Brightness,
            Monitors = _brightnessService.Monitors.Select(m => new MonitorStateSnapshot
            {
                Index = m.Index,
                Name = m.Name,
                IsPrimary = m.IsPrimary,
                Brightness = _brightnessService.GetMonitorBrightness(m.Index),
            }).ToList(),
            SelectedMonitorIndex = _brightnessService.SelectedMonitorIndex,
            Muted = _volumeService.IsMuted,
            ActiveStream = _activeStream?.Id,
            CurrentView = _currentView,
            InputLocked = _inputLockService.IsLocked,
            TvName = _storage.Settings.TvName,
            AppVersion = UpdateService.CurrentVersionString,
            ShutdownTimerMinutes = _storage.Settings.ShutdownTimerMinutes,
            PlayerActive = _playerActive
        };
    }

    private void UpdateConnectionPill(ConnectionStatus status)
    {
        Color color;
        string text;
        switch (status)
        {
            case ConnectionStatus.Connected:
                color = Color.FromRgb(34, 197, 94);
                text = "CONECTADO";
                break;
            case ConnectionStatus.Connecting:
            case ConnectionStatus.Reconnecting:
            case ConnectionStatus.WakingServer:
                color = Color.FromRgb(245, 158, 11);
                text = status == ConnectionStatus.WakingServer ? "ACORDANDO SERVIDOR" : "CONECTANDO";
                break;
            default:
                color = Color.FromRgb(239, 68, 68);
                text = "NÃO CONECTADO";
                break;
        }

        var brush = new SolidColorBrush(color);
        StatusDot.Fill = brush;
        StatusLabel.Foreground = brush;
        StatusLabel.Text = text;
        StatusPill.BorderBrush = brush;
        ModalConnectionStatusText.Text = $"Status: {text}";
    }

    private async Task OpenStreamAsync(StreamProfile profile)
    {
        CloseAllModals();
        string transitionTitle = _activeStream == null
            ? $"Abrindo {profile.Name}..."
            : $"Mudando para {profile.Name}...";

        _hud.ShowTransition(transitionTitle, profile.Subtitle);

        _activeStream = profile;
        _currentView = "stream";
        HomeShellView.Visibility = Visibility.Collapsed;
        StreamingView.Visibility = Visibility.Visible;
        StreamingView.UpdateLayout();

        try
        {
            await WebViewHost.OpenStreamAsync(profile);
            _playerActive = false;
            _playerStateTimer.Start();
            _ = _relayClient.SendStateAsync(BuildStateSnapshot());

            // Ensure transition overlay hides even if page takes a moment
            await Task.Delay(1400);
            _hud.HideTransition();
        }
        catch (Exception ex)
        {
            _activeStream = null;
            _currentView = "home";
            StreamingView.Visibility = Visibility.Collapsed;
            HomeShellView.Visibility = Visibility.Visible;
            _hud.HideTransition();
            _hud.ShowToast($"Erro ao abrir {profile.Name}: {ex.Message}", "error");
        }
    }

    private async Task ReturnToHomeAsync()
    {
        if (_currentView == "home")
        {
            CloseAllModals();
            return;
        }

        _hud.ShowTransition("Voltando para o Início...", "SmartTV");
        WebViewHost.NavigateBlank();

        _playerStateTimer.Stop();
        _playerActive = false;
        _activeStream = null;
        _currentView = "home";
        StreamingView.Visibility = Visibility.Collapsed;
        HomeShellView.Visibility = Visibility.Visible;

        _ = _relayClient.SendStateAsync(BuildStateSnapshot());

        if (_pendingUpdate != null && !_isApplyingUpdate)
        {
            _ = HandleAutomaticUpdateAsync(_pendingUpdate);
        }

        await Task.Delay(350);
        _hud.HideTransition();

        if (_streamButtons.Count > 0)
        {
            _streamButtons[0].Focus();
        }
    }

    // Internal (not private) so the tray/background handler in App can replay
    // a command here after waking/creating this window (see WakeWindowAndReplay).
    internal async Task HandleRemoteCommandAsync(RemoteCommandEventArgs args)
    {
        string action = args.Action.ToUpperInvariant();

        if (action != "TOGGLE_INPUT_LOCK" && action != "MINIMIZE_WINDOW" && action != "MOUSE_MOVE" && action != "MOUSE_CLICK" && action != "SHOW_WINDOW" && !_inputLockService.IsLocked)
        {
            _inputLockService.Lock("Modo Controle ativo");
        }

        switch (action)
        {
            case "VOL_UP":
                _volumeService.VolumeUp(_storage.Settings.VolumeStep);
                return;
            case "VOL_DOWN":
                _volumeService.VolumeDown(_storage.Settings.VolumeStep);
                return;
            case "MUTE":
                _volumeService.ToggleMute();
                return;
            case "SET_VOLUME":
                if (args.GetPayloadInt("volume") is int vol)
                {
                    _volumeService.SetVolume(vol);
                }
                return;
            case "SET_BRIGHTNESS":
                if (args.GetPayloadInt("brightness") is int brightness)
                {
                    int monitorIndex = args.GetPayloadInt("monitorIndex")
                        ?? _brightnessService.SelectedMonitorIndex;
                    _brightnessService.SetBrightness(monitorIndex, brightness);
                }
                return;
            case "SET_MONITOR":
                if (args.GetPayloadInt("monitorIndex") is int selectedIndex)
                {
                    _brightnessService.SelectMonitor(selectedIndex);
                }
                return;
            case "TOGGLE_INPUT_LOCK":
                _inputLockService.Toggle();
                return;
            case "TOGGLE_FULLSCREEN":
                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Maximized;
                    WindowStyle = WindowStyle.None;
                    Activate();
                    _hud.Show();
                    _hud.SyncBounds(this);
                    _hud.ShowToast("Tela cheia restaurada", "info");
                }
                else if (WindowState == WindowState.Maximized && WindowStyle == WindowStyle.None)
                {
                    WindowStyle = WindowStyle.SingleBorderWindow;
                    WindowState = WindowState.Normal;
                    Width = 1280;
                    Height = 720;
                    _hud.SyncBounds(this);
                    _hud.ShowToast("Modo janela ativado", "info");
                }
                else
                {
                    WindowStyle = WindowStyle.None;
                    WindowState = WindowState.Maximized;
                    Activate();
                    _hud.SyncBounds(this);
                    _hud.ShowToast("Modo tela cheia ativado", "info");
                }
                return;
            case "MINIMIZE_WINDOW":
                _inputLockService.Unlock("Janela minimizada pelo controle");
                _hud.Hide();
                WindowState = WindowState.Minimized;
                return;
            case "HOME":
                await ReturnToHomeAsync();
                return;
            case "OPEN_STREAM":
                var streamId = args.GetPayloadString("streamId") ?? args.GetPayloadString("id");
                var profile = StreamProfile.GetById(streamId);
                if (profile != null)
                {
                    await OpenStreamAsync(profile);
                }
                return;
            case "MENU":
                if (_currentView == "stream")
                {
                    _hud.ToggleQuickMenu(_activeStream?.Name);
                }
                else
                {
                    OpenConnectionModal();
                }
                return;
            case "CHECK_UPDATES":
                OpenUpdatesModal();
                await RunCheckUpdatesAsync();
                return;
            case "SHUTDOWN_PC":
                int seconds = args.GetPayloadInt("seconds") ?? _storage.Settings.ShutdownTimerMinutes * 60;
                string label = args.GetPayloadString("label") ?? $"{(seconds / 60)} min";
                string shutdownExe = System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe");
                try
                {
                    // Cancel any previous timer first so the new timer applies cleanly
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = shutdownExe,
                        Arguments = "-a",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    })?.WaitForExit(1500);

                    // "Agora" (-t 0) also gets /f so an open app dialog cannot hold the shutdown
                    string shutdownArgs = seconds <= 0 ? "-s -f -t 0" : $"-s -t {Math.Max(0, seconds)}";
                    var shutdownProc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = shutdownExe,
                        Arguments = shutdownArgs,
                        CreateNoWindow = true,
                        UseShellExecute = false
                    });
                    shutdownProc?.WaitForExit(3000);
                    if (shutdownProc is { HasExited: true, ExitCode: not 0 })
                    {
                        throw new InvalidOperationException($"shutdown.exe retornou {shutdownProc.ExitCode}");
                    }
                    shutdownProc?.Dispose();

                    string msg = seconds <= 0
                        ? "Desligando o PC agora..."
                        : $"PC programado para desligar em {label}";
                    _hud.ShowToast(msg, "warning");
                    _ = _relayClient.SendFeedbackAsync("info", msg);
                }
                catch (Exception ex)
                {
                    _hud.ShowToast($"Erro ao agendar desligamento: {ex.Message}", "error");
                    _ = _relayClient.SendFeedbackAsync("error", $"Erro ao desligar o PC: {ex.Message}");
                }
                return;
            case "CANCEL_SHUTDOWN":
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "shutdown.exe",
                        Arguments = "-a",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    });
                    _hud.ShowToast("Desligamento do PC cancelado!", "success");
                    _ = _relayClient.SendFeedbackAsync("success", "Desligamento do PC cancelado!");
                }
                catch (Exception ex)
                {
                    _hud.ShowToast($"Erro ao cancelar desligamento: {ex.Message}", "error");
                    _ = _relayClient.SendFeedbackAsync("error", $"Erro ao cancelar desligamento: {ex.Message}");
                }
                return;
            case "EXIT_APP":
                await ShutdownGracefullyAsync();
                return;
            case "LIST_AUDIO_OUTPUTS":
                try
                {
                    var outputs = _audioOutputService.ListOutputs();
                    // Key MUST be audioOutputs — the phone merges this patch into
                    // TvState and reads state.audioOutputs, not state.outputs.
                    var payload = new
                    {
                        audioOutputs = outputs.Select(o => new
                        {
                            id = o.Id,
                            name = o.Name,
                            isDefault = o.IsDefault
                        }).ToArray()
                    };
                    await _relayClient.SendStatePatchAsync(payload);
                }
                catch (Exception ex)
                {
                    _hud.ShowToast($"Erro ao listar saídas: {ex.Message}", "error");
                }
                return;
            case "SET_AUDIO_OUTPUT":
                string? deviceId = args.GetPayloadString("deviceId");
                if (!string.IsNullOrWhiteSpace(deviceId))
                {
                    bool ok = _audioOutputService.SetDefaultOutput(deviceId);
                    if (ok)
                    {
                        var current = _audioOutputService.GetDefaultOutput();
                        string friendly = current?.Name ?? "Saída alterada";
                        _hud.ShowToast($"Saída: {friendly}", "success");
                        _ = _relayClient.SendFeedbackAsync("success", $"Saída alterada: {friendly}");
                    }
                    else
                    {
                        _hud.ShowToast("Erro ao trocar saída de som", "error");
                    }
                }
                return;
            case "MOUSE_MOVE":
                MouseControlService.MoveRelative(args.GetPayloadInt("dx") ?? 0, args.GetPayloadInt("dy") ?? 0);
                return;
            case "MOUSE_CLICK":
                MouseControlService.Click(args.GetPayloadString("button"));
                return;
            case "TOUCHPAD_ACTIVE":
                // Gaveta do touchpad do celular aberta/fechada: enquanto aberta,
                // forçamos o cursor a ficar visível na TV; ao fechar, restaura o
                // estado normal (escondido se o input estiver travado).
                _touchpadCursorForcedVisible = (args.GetPayloadInt("active") ?? 0) != 0;
                ApplyCursorOverride();
                return;
            case "SHOW_WINDOW":
                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Normal;
                }
                Show();
                Activate();
                return;
        }

        if (_currentView == "stream")
        {
            string? text = args.GetPayloadString("text");
            bool handled = await WebViewHost.SendNavigationActionAsync(action, text);
            if (!handled && action == "OK")
            {
                _ = _relayClient.SendFeedbackAsync("error", "O botão OK não ativou o item em foco");
            }
            else if (!handled && action == "OPEN_EPISODES")
            {
                _ = _relayClient.SendFeedbackAsync("info", "Lista de episódios não disponível neste conteúdo.");
            }
        }
        else
        {
            HandleHomeDPad(action);
        }
    }

    private int _selectedStreamIndex = 0;

    private void HandleHomeDPad(string action)
    {
        if (action == "BACK")
        {
            CloseAllModals();
            return;
        }

        if (action == "OK" || action == "KEY_ENTER")
        {
            if (_streamButtons.Count > 0 && _selectedStreamIndex >= 0 && _selectedStreamIndex < _streamButtons.Count)
            {
                var btn = _streamButtons[_selectedStreamIndex];
                btn.Focus();
                btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            return;
        }

        if (_streamButtons.Count == 0) return;

        if (action == "LEFT")
        {
            _selectedStreamIndex = (_selectedStreamIndex - 1 + _streamButtons.Count) % _streamButtons.Count;
            _streamButtons[_selectedStreamIndex].Focus();
        }
        else if (action == "RIGHT")
        {
            _selectedStreamIndex = (_selectedStreamIndex + 1) % _streamButtons.Count;
            _streamButtons[_selectedStreamIndex].Focus();
        }
        else if (action == "UP" || action == "DOWN")
        {
            _streamButtons[_selectedStreamIndex].Focus();
        }
    }

    private void ToggleFullscreen()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            Activate();
            _hud.Show();
            _hud.SyncBounds(this);
            _hud.ShowToast("Tela cheia ativada", "info");
        }
        else if (WindowState == WindowState.Maximized && WindowStyle == WindowStyle.None)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = WindowState.Normal;
            Width = 1280;
            Height = 720;
            _hud.SyncBounds(this);
            _hud.ShowToast("Saiu da tela cheia (aperte F para voltar)", "info");
        }
        else
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            Activate();
            _hud.SyncBounds(this);
            _hud.ShowToast("Modo tela cheia ativado (aperte F para sair)", "info");
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // In stream view the page-level JS listener owns F/F11 (typing-aware);
        // handling them here too toggled the menu twice per press.
        if (_currentView == "home" && e.Key == Key.F && Keyboard.FocusedElement is not TextBox)
        {
            _hud.ToggleQuickMenu(_activeStream?.Name ?? "SmartTV");
            e.Handled = true;
            return;
        }

        if (_currentView == "home" && e.Key == Key.F11 && Keyboard.FocusedElement is not TextBox)
        {
            ToggleFullscreen();
            e.Handled = true;
            return;
        }

        if (_currentView == "home")
        {
            if (e.Key == Key.Escape)
            {
                if (IsAnyModalOpen())
                {
                    CloseAllModals();
                    e.Handled = true;
                }
            }
        }
        else if (_currentView == "stream")
        {
            if (e.Key == Key.Home)
            {
                _ = ReturnToHomeAsync();
                e.Handled = true;
            }
        }
    }

    private bool IsAnyModalOpen() =>
        ConnectionModal.Visibility == Visibility.Visible ||
        RemoveDeviceConfirmModal.Visibility == Visibility.Visible ||
        UpdatesModal.Visibility == Visibility.Visible ||
        RestartAfterUpdateModal.Visibility == Visibility.Visible ||
        SettingsModal.Visibility == Visibility.Visible ||
        ExitModal.Visibility == Visibility.Visible;

    private void CloseAllModals()
    {
        ConnectionModal.Visibility = Visibility.Collapsed;
        RemoveDeviceConfirmModal.Visibility = Visibility.Collapsed;
        UpdatesModal.Visibility = Visibility.Collapsed;
        RestartAfterUpdateModal.Visibility = Visibility.Collapsed;
        SettingsModal.Visibility = Visibility.Collapsed;
        ExitModal.Visibility = Visibility.Collapsed;
    }

    private void RefreshPairedDevicesUI(IReadOnlyList<PairedDevice>? devices = null)
    {
        var list = devices ?? _storage.GetPairedDevices();
        PairedDevicesList.ItemsSource = null;
        PairedDevicesList.ItemsSource = list;
        PairedCountText.Text = $"{list.Count} / {LocalStorageService.MaxPairedDevices} aparelhos";
        NoPairedDevicesText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnRemovePairedDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string phoneId || string.IsNullOrWhiteSpace(phoneId))
            return;

        var device = _storage.GetPairedDevices().FirstOrDefault(d => d.PhoneId == phoneId);
        _pendingRemovePhoneId = phoneId;
        string displayName = device?.DeviceName ?? "este aparelho";
        RemoveDeviceConfirmText.Text = $"Deseja realmente remover \"{displayName}\"? Ele será desconectado imediatamente e precisará parear novamente.";
        RemoveDeviceConfirmModal.Visibility = Visibility.Visible;
    }

    private void BtnCancelRemoveDevice_Click(object sender, RoutedEventArgs e)
    {
        _pendingRemovePhoneId = null;
        RemoveDeviceConfirmModal.Visibility = Visibility.Collapsed;
    }

    private async void BtnConfirmRemoveDevice_Click(object sender, RoutedEventArgs e)
    {
        var phoneId = _pendingRemovePhoneId;
        _pendingRemovePhoneId = null;
        RemoveDeviceConfirmModal.Visibility = Visibility.Collapsed;

        if (string.IsNullOrWhiteSpace(phoneId))
            return;

        var device = _storage.GetPairedDevices().FirstOrDefault(d => d.PhoneId == phoneId);
        if (_storage.RemovePairedDevice(phoneId))
        {
            RefreshPairedDevicesUI();
            try
            {
                await _relayClient.RevokePhoneAsync(phoneId);
            }
            catch { }
            _hud.ShowToast($"Aparelho removido: {device?.DeviceName ?? phoneId}", "info");
        }
    }

    private string _currentPairCode = string.Empty;
    private bool _isPairCodeVisible = true;

    private void DisplayPairCode(string code, bool persist)
    {
        if (string.IsNullOrWhiteSpace(code)) return;
        _currentPairCode = code.Trim();

        if (persist && _storage.Settings.SavedPairCode != _currentPairCode)
        {
            _storage.Settings.SavedPairCode = _currentPairCode;
            _storage.SaveSettings();
        }

        UpdatePairCodeDisplayText();

        try
        {
            QrCodeImage.Source = _pairingService.GenerateQrCodeBitmap(_storage.Settings.RemoteWebBaseUrl, _currentPairCode);
            PairUrlText.Text = _pairingService.BuildPairingUrl(_storage.Settings.RemoteWebBaseUrl, _currentPairCode);
        }
        catch
        {
            // Ignore QR errors
        }
    }

    private void UpdatePairCodeDisplayText()
    {
        if (string.IsNullOrWhiteSpace(_currentPairCode))
        {
            PairCodeText.Text = "- - -   - - -";
            return;
        }

        if (!_isPairCodeVisible)
        {
            PairCodeText.Text = "• • •   • • •";
            BtnToggleCodeVisibility.Content = "Ver Código";
            return;
        }

        BtnToggleCodeVisibility.Content = "Ocultar Código";
        PairCodeText.Text = _currentPairCode.Length == 6
            ? $"{_currentPairCode[0]} {_currentPairCode[1]} {_currentPairCode[2]}   {_currentPairCode[3]} {_currentPairCode[4]} {_currentPairCode[5]}"
            : _currentPairCode;
    }

    private bool _pairCodeSyncedOnce = false;

    private void OpenConnectionModal()
    {
        CloseAllModals();
        RefreshPairedDevicesUI();

        var saved = _storage.Settings.SavedPairCode;
        if (string.IsNullOrWhiteSpace(saved))
        {
            saved = Random.Shared.Next(100000, 999999).ToString();
        }

        DisplayPairCode(saved, persist: true);
        ConnectionModal.Visibility = Visibility.Visible;

        if (!_pairCodeSyncedOnce && _relayClient.Status == ConnectionStatus.Connected)
        {
            _pairCodeSyncedOnce = true;
            _ = _relayClient.RequestPairCodeAsync();
        }
    }

    private void BtnToggleCodeVisibility_Click(object sender, RoutedEventArgs e)
    {
        _isPairCodeVisible = !_isPairCodeVisible;
        UpdatePairCodeDisplayText();
    }

    private void BtnCopyCode_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_currentPairCode))
        {
            Clipboard.SetText(_currentPairCode);
            _hud.ShowToast($"Código {_currentPairCode} copiado!", "success");
        }
    }

    private void OpenUpdatesModal()
    {
        CloseAllModals();
        CurrentVersionLabel.Text = $"Versão atual: v{UpdateService.CurrentVersionString}";
        UpdatesModal.Visibility = Visibility.Visible;
    }

    private void OpenSettingsModal()
    {
        CloseAllModals();
        TxtRelayUrl.Text = _storage.Settings.RelayUrl;
        TxtRemoteWebUrl.Text = _storage.Settings.RemoteWebBaseUrl;
        TxtVolumeStep.Text = _storage.Settings.VolumeStep.ToString();
        TxtMonitorIndex.Text = _storage.Settings.MonitorIndex.ToString();
        ChkAutoLock.IsChecked = _storage.Settings.AutoLockInputOnRemote;
        ChkStartWithWindows.IsChecked = _storage.Settings.StartWithWindows;
        SettingsModal.Visibility = Visibility.Visible;
    }

    private void BtnConnection_Click(object sender, RoutedEventArgs e) => OpenConnectionModal();
    private void BtnUpdates_Click(object sender, RoutedEventArgs e) => OpenUpdatesModal();
    private void BtnSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsModal();

    private void BtnExit_Click(object sender, RoutedEventArgs e)
    {
        CloseAllModals();
        ExitModal.Visibility = Visibility.Visible;
    }

    private void BtnCloseModals_Click(object sender, RoutedEventArgs e) => CloseAllModals();

    private async void BtnRefreshCode_Click(object sender, RoutedEventArgs e)
    {
        var newLocalCode = Random.Shared.Next(100000, 999999).ToString();
        DisplayPairCode(newLocalCode, persist: true);
        if (_relayClient.Status == ConnectionStatus.Connected)
        {
            await _relayClient.RequestPairCodeAsync();
        }
    }

    private async void BtnCheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        await RunCheckUpdatesAsync();
    }

    private async Task RunCheckUpdatesAsync(bool userInitiated = true)
    {
        BtnCheckUpdates.IsEnabled = false;
        BtnApplyUpdate.Visibility = Visibility.Collapsed;
        UpdateProgressBar.Visibility = Visibility.Collapsed;
        UpdateProgressPercentText.Visibility = Visibility.Collapsed;
        UpdateStatusText.Text = "Verificando atualizações...";

        try
        {
            _pendingUpdate = await _updateService.CheckForUpdatesAsync();
            if (_pendingUpdate != null)
            {
                UpdateStatusText.Text = $"Nova versão disponível: v{_pendingUpdate.Version}!\n{_pendingUpdate.EffectiveReleaseNotes}";
                BtnApplyUpdate.Visibility = Visibility.Visible;
                _hud.ShowToast($"Atualização disponível: v{_pendingUpdate.Version}!", "info");
            }
            else
            {
                UpdateStatusText.Text = $"Você já está na versão mais recente (v{UpdateService.CurrentVersionString}).";
                if (userInitiated)
                {
                    _hud.ShowToast("Você já está na versão mais recente.", "info");
                }
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"Não foi possível verificar atualizações: {ex.Message}";
            if (userInitiated)
            {
                _hud.ShowToast($"Falha ao verificar atualização: {ex.Message}", "error");
            }
        }
        finally
        {
            BtnCheckUpdates.IsEnabled = true;
        }
    }

    private async void BtnApplyUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate == null) return;

        BtnApplyUpdate.IsEnabled = false;
        BtnCheckUpdates.IsEnabled = false;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateProgressPercentText.Visibility = Visibility.Visible;

        var progress = new Progress<UpdateProgress>(p =>
        {
            UpdateStatusText.Text = p.StatusMessage;
            UpdateProgressBar.Value = p.Percentage;
            UpdateProgressPercentText.Text = $"{p.Percentage:0}%";
        });

        try
        {
            bool applied = await _updateService.DownloadAndApplyUpdateAsync(
                _pendingUpdate,
                progress,
                launchAfterApply: false);
            if (applied)
            {
                UpdatesModal.Visibility = Visibility.Collapsed;
                RestartAfterUpdateModal.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"Erro ao aplicar atualização: {ex.Message}";
            BtnApplyUpdate.IsEnabled = true;
            BtnCheckUpdates.IsEnabled = true;
        }
    }

    private void BtnRestartLater_Click(object sender, RoutedEventArgs e)
    {
        RestartAfterUpdateModal.Visibility = Visibility.Collapsed;
        _hud.ShowToast("Atualização pronta! Será aberta ao reiniciar o SmartTV.", "info");
    }

    private async void BtnRestartNow_Click(object sender, RoutedEventArgs e)
    {
        RestartAfterUpdateModal.Visibility = Visibility.Collapsed;
        _hud.ShowTransition("Reiniciando SmartTV...", "Abrindo a nova versão...");
        UpdateService.LaunchUpdatedProcess();
        await Task.Delay(150);
        Environment.Exit(0);
    }

    private async void BtnSaveSettings_Click(object sender, RoutedEventArgs e)
    {
        CloseAllModals();
        _hud.ShowTransition("Salvando...", "Aplicando configurações");

        _storage.Settings.RelayUrl = TxtRelayUrl.Text.Trim();
        _storage.Settings.RemoteWebBaseUrl = TxtRemoteWebUrl.Text.Trim();
        if (int.TryParse(TxtVolumeStep.Text, out int step))
        {
            _storage.Settings.VolumeStep = Math.Clamp(step, 1, 20);
        }
        if (int.TryParse(TxtMonitorIndex.Text, out int mon))
        {
            _storage.Settings.MonitorIndex = Math.Max(0, mon);
        }
        _storage.Settings.AutoLockInputOnRemote = ChkAutoLock.IsChecked == true;
        _storage.Settings.StartWithWindows = ChkStartWithWindows.IsChecked == true;
        if (int.TryParse(TxtShutdownTimer.Text, out int minutes))
        {
            _storage.Settings.ShutdownTimerMinutes = Math.Clamp(minutes, 1, 60);
        }
        TrayStartupService.ApplyStartupRegistration(_storage.Settings.StartWithWindows);
        _storage.SaveSettings();

        await Task.Delay(450);
        _hud.HideTransition();
        _hud.ShowToast("Configurações salvas!", "success");
    }

    private async void BtnClearCache_Click(object sender, RoutedEventArgs e)
    {
        _hud.ShowTransition("Limpando cache...", "Mantendo suas contas conectadas");
        await WebViewHost.ClearBrowsingCacheAsync();
        await Task.Delay(400);
        _hud.HideTransition();
        _hud.ShowToast("Cache limpo com sucesso!", "success");
    }

    private async void BtnConfirmExit_Click(object sender, RoutedEventArgs e)
    {
        await ShutdownGracefullyAsync();
    }

    private async Task ShutdownGracefullyAsync()
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;

        CloseAllModals();
        _hud.ShowTransition("Saindo...", "Encerrando SmartTV");
        _inputLockService.Unlock("Encerrando aplicativo");

        try
        {
            await Task.WhenAny(_relayClient.StopAsync(), Task.Delay(600));
        }
        catch { }

        await Task.Delay(250);
        try { _hud.Close(); } catch { }
        try { ((App)Application.Current).TrayService?.Dispose(); } catch { }
        Application.Current.Shutdown(0);
        Environment.Exit(0);
    }

    /// <summary>
    /// Aplica a visibilidade do cursor do sistema e do WebView. Enquanto a
    /// gaveta do touchpad do celular está aberta (_touchpadCursorForcedVisible),
    /// o cursor fica visível para o usuário enxergar o ponteiro ao mover/clicar
    /// pelo controle — mesmo com o input do PC travado pelo controle remoto, já
    /// que os eventos do touchpad são injetados via SendInput e contornam o
    /// bloqueio físico. Ao fechar a gaveta, volta ao estado normal do bloqueio.
    /// </summary>
    private void ApplyCursorOverride()
    {
        // CSS cursor:none só cobre a página web. Também escondemos o cursor
        // real do SO (contador ShowCursor) e o override do WPF para o
        // ponteiro sumir de verdade em toda a app enquanto travado — sem
        // seta semi-visível piscando em bordas/HUD/shell home.
        bool hidden = _inputLockService.IsLocked && !_touchpadCursorForcedVisible;
        _ = WebViewHost.SetCursorHiddenAsync(hidden);
        Mouse.OverrideCursor = hidden ? Cursors.None : null;
        SetSystemCursorHidden(hidden);
    }

    /// <summary>
    /// Shows/hides the real OS cursor via ShowCursor's internal counter
    /// (screen-wide, works outside WebView too).
    /// </summary>
    private void SetSystemCursorHidden(bool hidden)
    {
        if (hidden)
        {
            while (ShowCursor(false) >= 0) { }
        }
        else
        {
            while (ShowCursor(true) < 0) { }
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int ShowCursor([MarshalAs(UnmanagedType.Bool)] bool bShow);
}
