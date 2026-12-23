using NAudio.Wave;
using NotchFlow.App.ViewModels;
using NotchFlow.Services.Audio;

namespace NotchFlow.Tests;

public class CallCheckTests
{
    [Fact]
    public void SpeakerChimeProvider_GeneratesBoundedClickFreeStereoSamples()
    {
        var provider = new SpeakerChimeProvider(sampleRate: 48000, channels: 2);
        var buf = new float[4096];
        int totalRead = 0;
        float maxAbs = 0;

        while (!provider.IsFinished)
        {
            int read = provider.Read(buf.AsSpan());
            if (read == 0) break;
            totalRead += read;
            for (int i = 0; i < read; i++)
                maxAbs = Math.Max(maxAbs, Math.Abs(buf[i]));
        }

        Assert.True(provider.IsFinished);
        Assert.Equal(48000 * 2 * 72 / 100, totalRead); // 3 notes * 0.24s * 48kHz * 2ch
        Assert.InRange(maxAbs, 0.1f, 0.25f);
    }

    [Fact]
    public void CalculateAudioLevel_ComputesNormalizedRmsForFloatAndPcm16()
    {
        var floatFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 1);
        var silence = new byte[400];
        Assert.Equal(0, SystemAudioService.CalculateAudioLevel(silence, silence.Length, floatFormat));

        var loud = new byte[400];
        for (int i = 0; i < 100; i++)
            BitConverter.GetBytes(0.15f).CopyTo(loud, i * 4);
        var level = SystemAudioService.CalculateAudioLevel(loud, loud.Length, floatFormat);
        Assert.InRange(level, 0.5, 0.9);

        var pcmFormat = new WaveFormat(16000, 16, 1);
        var pcmBuf = new byte[200];
        for (int i = 0; i < 100; i++)
            BitConverter.GetBytes((short)16384).CopyTo(pcmBuf, i * 2);
        Assert.Equal(1.0, SystemAudioService.CalculateAudioLevel(pcmBuf, pcmBuf.Length, pcmFormat));
    }

    [Fact]
    public void EvaluateMicTestResult_HandlesErrorGoodAndQuietLevels()
    {
        Assert.Contains("Couldn't access", CallCheckViewModel.EvaluateMicTestResult(-1));
        Assert.Contains("looks good", CallCheckViewModel.EvaluateMicTestResult(0.25));
        Assert.Contains("quiet", CallCheckViewModel.EvaluateMicTestResult(0.02));
    }

    [Fact]
    public void SystemAudioService_EnumeratesActiveDevicesSafely()
    {
        using var audio = new SystemAudioService();
        var outputs = audio.GetOutputDevices();
        var inputs = audio.GetInputDevices();
        Assert.NotNull(outputs);
        Assert.NotNull(inputs);
        Assert.False(string.IsNullOrWhiteSpace(audio.SelectedOutputDeviceName));
        Assert.False(string.IsNullOrWhiteSpace(audio.SelectedInputDeviceName));
    }
}
