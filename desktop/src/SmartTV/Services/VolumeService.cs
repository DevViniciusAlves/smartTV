using System;
using NAudio.CoreAudioApi;

namespace SmartTV.Services;

/// <summary>
/// Controls Windows master audio volume (0–100) and mute state using NAudio CoreAudioApi.
/// Safely falls back to in-memory state if no audio output device is present.
/// </summary>
public sealed class VolumeService : IDisposable
{
    private readonly object _sync = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private int _fallbackVolume = 50;
    private bool _fallbackMuted;
    private bool _disposed;

    /// <summary>
    /// Raised whenever the master volume or mute state changes.
    /// Parameters: (int volume, bool muted).
    /// </summary>
    public event Action<int, bool>? VolumeChanged;

    public bool IsAvailable
    {
        get
        {
            lock (_sync)
                return _device is not null;
        }
    }

    public int Volume
    {
        get
        {
            lock (_sync)
            {
                if (_device is null)
                    return _fallbackVolume;

                try
                {
                    return (int)Math.Round(_device.AudioEndpointVolume.MasterVolumeLevelScalar * 100f);
                }
                catch
                {
                    return _fallbackVolume;
                }
            }
        }
    }

    public bool IsMuted
    {
        get
        {
            lock (_sync)
            {
                if (_device is null)
                    return _fallbackMuted;

                try
                {
                    return _device.AudioEndpointVolume.Mute;
                }
                catch
                {
                    return _fallbackMuted;
                }
            }
        }
    }

    public VolumeService()
    {
        InitializeDevice();
    }

    private void InitializeDevice()
    {
        lock (_sync)
        {
            try
            {
                _enumerator = new MMDeviceEnumerator();
                _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                _device.AudioEndpointVolume.OnVolumeNotification += OnAudioVolumeNotification;
            }
            catch
            {
                _device = null;
            }
        }
    }

    private void OnAudioVolumeNotification(AudioVolumeNotificationData data)
    {
        var vol = Math.Clamp((int)Math.Round(data.MasterVolume * 100f), 0, 100);
        var muted = data.Muted;
        VolumeChanged?.Invoke(vol, muted);
    }

    public void SetVolume(int volume)
    {
        var clamped = Math.Clamp(volume, 0, 100);
        bool muted;

        lock (_sync)
        {
            _fallbackVolume = clamped;

            if (_device is not null)
            {
                try
                {
                    _device.AudioEndpointVolume.MasterVolumeLevelScalar = clamped / 100f;
                    if (clamped > 0 && _device.AudioEndpointVolume.Mute)
                        _device.AudioEndpointVolume.Mute = false;
                    return; // OnAudioVolumeNotification will fire VolumeChanged
                }
                catch
                {
                    // Fall through to fallback notification
                }
            }

            if (clamped > 0)
                _fallbackMuted = false;
            muted = _fallbackMuted;
        }

        VolumeChanged?.Invoke(clamped, muted);
    }

    public void VolumeUp(int step = 5) => SetVolume(Volume + Math.Max(1, step));

    public void VolumeDown(int step = 5) => SetVolume(Volume - Math.Max(1, step));

    public void SetMute(bool muted)
    {
        int currentVol;

        lock (_sync)
        {
            _fallbackMuted = muted;

            if (_device is not null)
            {
                try
                {
                    _device.AudioEndpointVolume.Mute = muted;
                    return; // OnAudioVolumeNotification will fire VolumeChanged
                }
                catch
                {
                    // Fall through to fallback notification
                }
            }

            currentVol = _fallbackVolume;
        }

        VolumeChanged?.Invoke(currentVol, muted);
    }

    public void ToggleMute() => SetMute(!IsMuted);

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;

            if (_device is not null)
            {
                try
                {
                    _device.AudioEndpointVolume.OnVolumeNotification -= OnAudioVolumeNotification;
                    _device.Dispose();
                }
                catch
                {
                    // Ignore cleanup errors
                }
                _device = null;
            }

            _enumerator?.Dispose();
            _enumerator = null;
        }
    }
}
