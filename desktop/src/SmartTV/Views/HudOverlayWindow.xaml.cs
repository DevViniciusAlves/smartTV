using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace SmartTV.Views;

public partial class HudOverlayWindow : Window
{
    private readonly DispatcherTimer _volumeTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _quickMenuTimer;

    public event Action<string>? QuickMenuAction;

    public HudOverlayWindow()
    {
        InitializeComponent();

        _volumeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.0) };
        _volumeTimer.Tick += (_, _) =>
        {
            _volumeTimer.Stop();
            VolumeOsd.Visibility = Visibility.Collapsed;
        };

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBanner.Visibility = Visibility.Collapsed;
        };

        _quickMenuTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5.0) };
        _quickMenuTimer.Tick += (_, _) =>
        {
            _quickMenuTimer.Stop();
            QuickMenuBar.Visibility = Visibility.Collapsed;
        };
    }

    public void SyncBounds(Window ownerWindow)
    {
        if (ownerWindow == null) return;
        Left = ownerWindow.Left;
        Top = ownerWindow.Top;
        Width = ownerWindow.ActualWidth > 0 ? ownerWindow.ActualWidth : ownerWindow.Width;
        Height = ownerWindow.ActualHeight > 0 ? ownerWindow.ActualHeight : ownerWindow.Height;
    }

    public void ShowVolume(int volume, bool muted)
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                int clamped = Math.Clamp(volume, 0, 100);
                VolumeValueText.Text = muted ? "0" : clamped.ToString();
                VolumeIconText.Text = muted || clamped == 0 ? "🔇" : (clamped < 35 ? "🔈" : (clamped < 70 ? "🔉" : "🔊"));
                VolumeFillBar.Height = muted ? 0 : (180.0 * clamped / 100.0);
                VolumeFillBar.Background = muted
                    ? new SolidColorBrush(Color.FromRgb(239, 68, 68))
                    : new SolidColorBrush(Color.FromRgb(56, 189, 248));

                VolumeOsd.Visibility = Visibility.Visible;
                _volumeTimer.Stop();
                _volumeTimer.Start();
            }
            catch { }
        });
    }

    public void ShowToast(string message, string kind = "info")
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                ToastText.Text = message;
                Color accent = kind switch
                {
                    "success" => Color.FromRgb(34, 197, 94),
                    "warning" => Color.FromRgb(245, 158, 11),
                    "error" => Color.FromRgb(239, 68, 68),
                    _ => Color.FromRgb(56, 189, 248)
                };
                var brush = new SolidColorBrush(accent);
                ToastDot.Fill = brush;
                ToastBanner.BorderBrush = brush;

                ToastBanner.Visibility = Visibility.Visible;
                _toastTimer.Stop();
                _toastTimer.Start();
            }
            catch { }
        });
    }

    public void ShowTransition(string title, string subtitle = "")
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                TransitionTitleText.Text = title;
                TransitionSubtitleText.Text = subtitle;
                TransitionSubtitleText.Visibility = string.IsNullOrWhiteSpace(subtitle)
                    ? Visibility.Collapsed
                    : Visibility.Visible;
                TransitionOverlay.Visibility = Visibility.Visible;
            }
            catch { }
        });
    }

    public void HideTransition()
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                TransitionOverlay.Visibility = Visibility.Collapsed;
            }
            catch { }
        });
    }

    public void ToggleQuickMenu(string? streamName = null)
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (QuickMenuBar.Visibility == Visibility.Visible)
                {
                    QuickMenuBar.Visibility = Visibility.Collapsed;
                    _quickMenuTimer.Stop();
                    Owner?.Activate();
                    QuickMenuAction?.Invoke("CLOSE");
                }
                else
                {
                    QuickMenuHintText.Text = string.IsNullOrWhiteSpace(streamName)
                        ? "MENU RÁPIDO"
                        : streamName.ToUpperInvariant();
                    QuickMenuBar.Visibility = Visibility.Visible;
                    _quickMenuTimer.Stop();
                }
            }
            catch { }
        });
    }

    private void BtnQuickHome_Click(object sender, RoutedEventArgs e)
    {
        QuickMenuBar.Visibility = Visibility.Collapsed;
        Owner?.Activate();
        QuickMenuAction?.Invoke("HOME");
    }

    private void BtnQuickConnection_Click(object sender, RoutedEventArgs e)
    {
        QuickMenuBar.Visibility = Visibility.Collapsed;
        Owner?.Activate();
        QuickMenuAction?.Invoke("CONNECTION");
    }

    private void BtnQuickExit_Click(object sender, RoutedEventArgs e)
    {
        QuickMenuBar.Visibility = Visibility.Collapsed;
        Owner?.Activate();
        QuickMenuAction?.Invoke("EXIT");
    }

    private void BtnQuickClose_Click(object sender, RoutedEventArgs e)
    {
        QuickMenuBar.Visibility = Visibility.Collapsed;
        Owner?.Activate();
        QuickMenuAction?.Invoke("CLOSE");
    }
}
