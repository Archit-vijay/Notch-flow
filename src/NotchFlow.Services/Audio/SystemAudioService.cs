using NAudio.CoreAudioApi;

namespace NotchFlow.Services.Audio;

/// <summary>
/// Controls real Windows Master Output Volume and Default Microphone Mute state via CoreAudio MMDeviceAPI.
/// Fails gracefully if no audio endpoints are present (e.g., headless environments).
/// </summary>
public sealed class SystemAudioService : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDevice? _renderDevice;
    private MMDevice? _captureDevice;
    private bool _suppressCallback;

    public event EventHandler<double>? OutputVolumeChanged;
    public event EventHandler<bool>?   MicMuteChanged;

    public SystemAudioService()
    {
        TryAttachDevices();
    }

    public bool HasOutputDevice => _renderDevice is not null;
    public bool HasCaptureDevice => _captureDevice is not null;

    public double OutputVolumePercent
    {
        get
        {
            try
            {
                return _renderDevice is not null
                    ? Math.Round(_renderDevice.AudioEndpointVolume.MasterVolumeLevelScalar * 100.0)
                    : 50;
            }
            catch { return 50; }
        }
        set
        {
            try
            {
                if (_renderDevice is null) TryAttachDevices();
                if (_renderDevice is null) return;

                _suppressCallback = true;
                var scalar = (float)Math.Clamp(value / 100.0, 0.0, 1.0);
                _renderDevice.AudioEndpointVolume.MasterVolumeLevelScalar = scalar;
            }
            catch { }
            finally
            {
                _suppressCallback = false;
            }
        }
    }

    public bool IsMicMuted
    {
        get
        {
            try
            {
                return _captureDevice is not null && _captureDevice.AudioEndpointVolume.Mute;
            }
            catch { return false; }
        }
        set
        {
            try
            {
                if (_captureDevice is null) TryAttachDevices();
                if (_captureDevice is null) return;

                _suppressCallback = true;
                _captureDevice.AudioEndpointVolume.Mute = value;
                MicMuteChanged?.Invoke(this, value);
            }
            catch { }
            finally
            {
                _suppressCallback = false;
            }
        }
    }

    public bool ToggleMicMute()
    {
        var next = !IsMicMuted;
        IsMicMuted = next;
        return IsMicMuted;
    }

    private void TryAttachDevices()
    {
        try
        {
            _renderDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _renderDevice.AudioEndpointVolume.OnVolumeNotification += OnRenderVolumeNotification;
        }
        catch { _renderDevice = null; }

        try
        {
            _captureDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            _captureDevice.AudioEndpointVolume.OnVolumeNotification += OnCaptureVolumeNotification;
        }
        catch
        {
            try
            {
                _captureDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
                _captureDevice.AudioEndpointVolume.OnVolumeNotification += OnCaptureVolumeNotification;
            }
            catch { _captureDevice = null; }
        }
    }

    private void OnRenderVolumeNotification(AudioVolumeNotificationData data)
    {
        if (_suppressCallback) return;
        OutputVolumeChanged?.Invoke(this, Math.Round(data.MasterVolume * 100.0));
    }

    private void OnCaptureVolumeNotification(AudioVolumeNotificationData data)
    {
        if (_suppressCallback) return;
        MicMuteChanged?.Invoke(this, data.Muted);
    }

    public void Dispose()
    {
        if (_renderDevice is not null)
        {
            try { _renderDevice.AudioEndpointVolume.OnVolumeNotification -= OnRenderVolumeNotification; } catch { }
            _renderDevice.Dispose();
        }
        if (_captureDevice is not null)
        {
            try { _captureDevice.AudioEndpointVolume.OnVolumeNotification -= OnCaptureVolumeNotification; } catch { }
            _captureDevice.Dispose();
        }
        _enumerator.Dispose();
    }
}
