using NAudio.CoreAudioApi;
using NAudio.Wave;
using NotchFlow.Core.Models;

namespace NotchFlow.Services.Audio;

/// <summary>
/// Controls real Windows Master Output Volume, active speaker/microphone selection,
/// Default/Selected Microphone Mute state, speaker chime testing, and live microphone
/// level testing via CoreAudio MMDeviceAPI &amp; WASAPI.
/// Fails gracefully if no audio endpoints are present (e.g., headless environments).
/// </summary>
public sealed class SystemAudioService : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDevice? _renderDevice;
    private MMDevice? _captureDevice;
    private CancellationTokenSource? _speakerTestCts;
    private CancellationTokenSource? _micTestCts;
    private bool _suppressCallback;

    public event EventHandler<double>? OutputVolumeChanged;
    public event EventHandler<bool>?   MicMuteChanged;

    public SystemAudioService()
    {
        TryAttachDefaultRender();
        TryAttachDefaultCapture();
    }

    public bool HasOutputDevice => _renderDevice is not null;
    public bool HasCaptureDevice => _captureDevice is not null;

    public string? SelectedOutputDeviceId => TryGetDeviceId(_renderDevice);
    public string? SelectedInputDeviceId  => TryGetDeviceId(_captureDevice);

    public string SelectedOutputDeviceName => TryGetDeviceName(_renderDevice, "No speaker found");
    public string SelectedInputDeviceName  => TryGetDeviceName(_captureDevice, "No microphone found");

    public IReadOnlyList<AudioDeviceItem> GetOutputDevices()
        => EnumerateDevices(DataFlow.Render, Role.Multimedia);

    public IReadOnlyList<AudioDeviceItem> GetInputDevices()
        => EnumerateDevices(DataFlow.Capture, Role.Communications);

    public bool SelectOutputDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        try
        {
            var next = _enumerator.GetDevice(deviceId);
            if (next.DataFlow != DataFlow.Render || next.State != DeviceState.Active)
            {
                next.Dispose();
                return false;
            }

            StopSpeakerTest();
            ReplaceRenderDevice(next);
            OutputVolumeChanged?.Invoke(this, OutputVolumePercent);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool SelectInputDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        try
        {
            var next = _enumerator.GetDevice(deviceId);
            if (next.DataFlow != DataFlow.Capture || next.State != DeviceState.Active)
            {
                next.Dispose();
                return false;
            }

            StopMicTest();
            ReplaceCaptureDevice(next);
            MicMuteChanged?.Invoke(this, IsMicMuted);
            return true;
        }
        catch
        {
            return false;
        }
    }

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
                if (_renderDevice is null) TryAttachDefaultRender();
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
                if (_captureDevice is null) TryAttachDefaultCapture();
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

    public void StopSpeakerTest()
    {
        try { _speakerTestCts?.Cancel(); } catch { }
    }

    public void StopMicTest()
    {
        try { _micTestCts?.Cancel(); } catch { }
    }

    /// <summary>
    /// Plays a gentle stereo ascending chime directly through the selected output device.
    /// Returns true if playback completed normally, false if unavailable or cancelled.
    /// </summary>
    public async Task<bool> PlaySpeakerTestAsync(CancellationToken externalCt = default)
    {
        StopSpeakerTest();
        if (_renderDevice is null) TryAttachDefaultRender();
        if (_renderDevice is null) return false;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        _speakerTestCts = linked;
        var ct = linked.Token;

        return await Task.Run(async () =>
        {
            try
            {
                var chime = new SpeakerChimeProvider(sampleRate: 48000, channels: 2);
                using var output = new WasapiOut(_renderDevice, AudioClientShareMode.Shared, useEventSync: true, latency: 80);
                output.Init(chime);
                output.Play();

                while (output.PlaybackState == PlaybackState.Playing && !chime.IsFinished)
                {
                    if (ct.IsCancellationRequested)
                    {
                        output.Stop();
                        return false;
                    }
                    await Task.Delay(35, ct);
                }

                // Allow final buffered chime tail to drain cleanly
                if (!ct.IsCancellationRequested)
                    await Task.Delay(120, ct);

                output.Stop();
                return !ct.IsCancellationRequested;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (ReferenceEquals(_speakerTestCts, linked))
                    _speakerTestCts = null;
            }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Captures live audio from the selected microphone for <paramref name="duration"/> and
    /// reports normalized RMS levels (0..1) via <paramref name="onLevel"/> without speaker playback.
    /// Returns the peak level observed (0..1), or -1 if capture could not start.
    /// </summary>
    public async Task<double> RunMicTestAsync(
        Action<double> onLevel,
        TimeSpan duration,
        CancellationToken externalCt = default)
    {
        StopMicTest();
        if (_captureDevice is null) TryAttachDefaultCapture();
        if (_captureDevice is null) return -1;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        _micTestCts = linked;
        var ct = linked.Token;

        return await Task.Run(async () =>
        {
            double peak = 0;
            try
            {
                using var capture = new WasapiCapture(_captureDevice);
                var format = capture.WaveFormat;
                capture.DataAvailable += (_, args) =>
                {
                    var level = CalculateAudioLevel(args.Buffer, args.BytesRecorded, format);
                    if (level > peak) peak = level;
                    onLevel(level);
                };

                capture.StartRecording();
                try
                {
                    await Task.Delay(duration, ct);
                }
                catch (OperationCanceledException) { }
                finally
                {
                    try { capture.StopRecording(); } catch { }
                    onLevel(0);
                }

                return peak;
            }
            catch
            {
                onLevel(0);
                return -1;
            }
            finally
            {
                if (ReferenceEquals(_micTestCts, linked))
                    _micTestCts = null;
            }
        }, CancellationToken.None);
    }

    internal static double CalculateAudioLevel(byte[] buffer, int bytesRecorded, WaveFormat format)
    {
        if (buffer.Length == 0 || bytesRecorded <= 0)
            return 0;

        double sumSq = 0;
        int samples = 0;

        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            int count = Math.Min(bytesRecorded, buffer.Length) / 4;
            for (int i = 0; i < count; i++)
            {
                float sample = BitConverter.ToSingle(buffer, i * 4);
                sumSq += sample * sample;
                samples++;
            }
        }
        else if (format.BitsPerSample == 16)
        {
            int count = Math.Min(bytesRecorded, buffer.Length) / 2;
            for (int i = 0; i < count; i++)
            {
                double sample = BitConverter.ToInt16(buffer, i * 2) / 32768.0;
                sumSq += sample * sample;
                samples++;
            }
        }

        if (samples == 0) return 0;
        double rms = Math.Sqrt(sumSq / samples);
        // Scale conversational speech RMS (~0.02..0.25) smoothly into 0..1 UI meter range
        return Math.Clamp(rms * 4.5, 0.0, 1.0);
    }

    private IReadOnlyList<AudioDeviceItem> EnumerateDevices(DataFlow flow, Role defaultRole)
    {
        var result = new List<AudioDeviceItem>();
        try
        {
            string? defaultId = null;
            try
            {
                using var def = _enumerator.GetDefaultAudioEndpoint(flow, defaultRole);
                defaultId = def.ID;
            }
            catch { }

            var endpoints = _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
            foreach (var dev in endpoints)
            {
                using (dev)
                {
                    result.Add(new AudioDeviceItem(
                        dev.ID,
                        dev.FriendlyName,
                        string.Equals(dev.ID, defaultId, StringComparison.OrdinalIgnoreCase)));
                }
            }
        }
        catch { }

        return result.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void TryAttachDefaultRender()
    {
        try
        {
            ReplaceRenderDevice(_enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia));
        }
        catch { ReplaceRenderDevice(null); }
    }

    private void TryAttachDefaultCapture()
    {
        try
        {
            ReplaceCaptureDevice(_enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications));
        }
        catch
        {
            try
            {
                ReplaceCaptureDevice(_enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia));
            }
            catch { ReplaceCaptureDevice(null); }
        }
    }

    private void ReplaceRenderDevice(MMDevice? next)
    {
        if (_renderDevice is not null)
        {
            try { _renderDevice.AudioEndpointVolume.OnVolumeNotification -= OnRenderVolumeNotification; } catch { }
            _renderDevice.Dispose();
        }

        _renderDevice = next;
        if (_renderDevice is not null)
            _renderDevice.AudioEndpointVolume.OnVolumeNotification += OnRenderVolumeNotification;
    }

    private void ReplaceCaptureDevice(MMDevice? next)
    {
        if (_captureDevice is not null)
        {
            try { _captureDevice.AudioEndpointVolume.OnVolumeNotification -= OnCaptureVolumeNotification; } catch { }
            _captureDevice.Dispose();
        }

        _captureDevice = next;
        if (_captureDevice is not null)
            _captureDevice.AudioEndpointVolume.OnVolumeNotification += OnCaptureVolumeNotification;
    }

    private static string? TryGetDeviceId(MMDevice? dev)
    {
        try { return dev?.ID; } catch { return null; }
    }

    private static string TryGetDeviceName(MMDevice? dev, string fallback)
    {
        try
        {
            var name = dev?.FriendlyName;
            return string.IsNullOrWhiteSpace(name) ? fallback : name;
        }
        catch { return fallback; }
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
        StopSpeakerTest();
        StopMicTest();
        ReplaceRenderDevice(null);
        ReplaceCaptureDevice(null);
        _enumerator.Dispose();
    }
}

/// <summary>
/// Pure, allocation-free stereo chime generator (gentle ascending C5 -> E5 -> G5 triad)
/// for testing output speakers without shipping external audio files.
/// </summary>
internal sealed class SpeakerChimeProvider : ISampleProvider
{
    private static readonly double[] NotesHz = [523.25, 659.25, 783.99];
    private readonly int _noteFrames;
    private readonly int _totalFrames;
    private int _frameIndex;

    public WaveFormat WaveFormat { get; }
    public bool IsFinished => _frameIndex >= _totalFrames;

    public SpeakerChimeProvider(int sampleRate = 48000, int channels = 2)
    {
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        _noteFrames = (int)(sampleRate * 0.24);
        _totalFrames = _noteFrames * NotesHz.Length;
    }

    public int Read(Span<float> buffer)
    {
        int channels = WaveFormat.Channels;
        int framesRequested = buffer.Length / channels;
        int written = 0;

        for (int f = 0; f < framesRequested && _frameIndex < _totalFrames; f++, _frameIndex++)
        {
            int noteIdx = Math.Min(_frameIndex / _noteFrames, NotesHz.Length - 1);
            int local = _frameIndex % _noteFrames;
            double progress = (double)local / _noteFrames;

            // Smooth cosine attack + exponential-like fade-out envelope (click-free)
            double env = progress < 0.08
                ? Math.Sin(progress / 0.08 * Math.PI * 0.5)
                : Math.Pow(1.0 - (progress - 0.08) / 0.92, 1.8);

            double sample = Math.Sin(2.0 * Math.PI * NotesHz[noteIdx] * _frameIndex / WaveFormat.SampleRate) * env * 0.22;

            for (int c = 0; c < channels; c++)
                buffer[written++] = (float)sample;
        }

        return written;
    }
}
