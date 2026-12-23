using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NotchFlow.Core.Models;
using NotchFlow.Services.Audio;

namespace NotchFlow.App.ViewModels;

public partial class CallCheckViewModel : ObservableObject, IDisposable
{
    public const string DefaultSubtitle = "Test your mic and speaker before you join.";
    private static readonly TimeSpan MicTestDuration = TimeSpan.FromSeconds(3.5);

    private readonly SystemAudioService _audio;
    private readonly Dispatcher? _dispatcher;
    private readonly DispatcherTimer? _statusResetTimer;

    public ObservableCollection<AudioDeviceItem> OutputDevices { get; } = [];
    public ObservableCollection<AudioDeviceItem> InputDevices { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MicStatusTitle))]
    [NotifyPropertyChangedFor(nameof(MicStatusHint))]
    private bool _isMicMuted;

    public string MicStatusTitle => IsMicMuted ? "Mic muted" : "Mic on";
    public string MicStatusHint  => IsMicMuted ? "Click to unmute" : "Click to mute";

    [ObservableProperty]
    private string _selectedOutputName = "No speaker found";

    [ObservableProperty]
    private string _selectedInputName = "No microphone found";

    [ObservableProperty]
    private string _statusSubtitle = DefaultSubtitle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpeakerTestButtonText))]
    private bool _isTestingSpeaker;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MicTestButtonText))]
    private bool _isTestingMic;

    public string SpeakerTestButtonText => IsTestingSpeaker ? "Stop" : "Test";
    public string MicTestButtonText     => IsTestingMic ? "Stop" : "Test";

    [ObservableProperty]
    private double _micLevel; // 0..1 normalized live meter

    public CallCheckViewModel(SystemAudioService audio)
    {
        _audio = audio;
        _dispatcher = Application.Current?.Dispatcher;

        if (_dispatcher is not null)
        {
            _statusResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
            _statusResetTimer.Tick += (_, _) =>
            {
                _statusResetTimer.Stop();
                if (!IsTestingSpeaker && !IsTestingMic)
                    StatusSubtitle = DefaultSubtitle;
            };
        }

        IsMicMuted = _audio.IsMicMuted;
        _audio.MicMuteChanged += OnMicMuteChanged;
        RefreshDevices();
    }

    public void RefreshDevices()
    {
        OutputDevices.Clear();
        foreach (var d in _audio.GetOutputDevices())
            OutputDevices.Add(d);

        InputDevices.Clear();
        foreach (var d in _audio.GetInputDevices())
            InputDevices.Add(d);

        SelectedOutputName = _audio.SelectedOutputDeviceName;
        SelectedInputName  = _audio.SelectedInputDeviceName;
        IsMicMuted         = _audio.IsMicMuted;
    }

    [RelayCommand]
    public void ToggleMicMute()
    {
        IsMicMuted = _audio.ToggleMicMute();
    }

    [RelayCommand]
    public void SelectOutputDevice(AudioDeviceItem? device)
    {
        if (device is null) return;
        if (_audio.SelectOutputDevice(device.Id))
        {
            SelectedOutputName = device.Name;
            SetTransientStatus("Speaker updated.");
        }
    }

    [RelayCommand]
    public void SelectInputDevice(AudioDeviceItem? device)
    {
        if (device is null) return;
        if (_audio.SelectInputDevice(device.Id))
        {
            SelectedInputName = device.Name;
            IsMicMuted = _audio.IsMicMuted;
            SetTransientStatus("Microphone updated.");
        }
    }

    [RelayCommand]
    public async Task ToggleSpeakerTestAsync()
    {
        if (IsTestingSpeaker)
        {
            _audio.StopSpeakerTest();
            IsTestingSpeaker = false;
            StatusSubtitle = DefaultSubtitle;
            return;
        }

        _statusResetTimer?.Stop();
        IsTestingSpeaker = true;
        StatusSubtitle = "Playing test chime…";

        var completed = await _audio.PlaySpeakerTestAsync();

        RunOnUi(() =>
        {
            IsTestingSpeaker = false;
            if (completed)
                SetTransientStatus("Speaker chime played.");
            else if (!_audio.HasOutputDevice)
                SetTransientStatus("No active speaker found.");
            else
                StatusSubtitle = DefaultSubtitle;
        });
    }

    [RelayCommand]
    public async Task ToggleMicTestAsync()
    {
        if (IsTestingMic)
        {
            _audio.StopMicTest();
            IsTestingMic = false;
            MicLevel = 0;
            StatusSubtitle = DefaultSubtitle;
            return;
        }

        if (IsMicMuted)
        {
            SetTransientStatus("Mic is muted — unmute to test.");
            return;
        }

        _statusResetTimer?.Stop();
        IsTestingMic = true;
        MicLevel = 0;
        StatusSubtitle = "Listening… speak into your mic.";

        var peak = await _audio.RunMicTestAsync(
            lvl => RunOnUi(() =>
            {
                // Smooth rise/decay so the bar feels alive rather than jittery
                MicLevel = lvl > MicLevel ? lvl : (MicLevel * 0.65 + lvl * 0.35);
            }),
            MicTestDuration);

        RunOnUi(() =>
        {
            IsTestingMic = false;
            MicLevel = 0;
            SetTransientStatus(EvaluateMicTestResult(peak));
        });
    }

    internal static string EvaluateMicTestResult(double peakLevel)
    {
        if (peakLevel < 0) return "Couldn't access microphone.";
        if (peakLevel >= 0.08) return "Mic looks good — input detected.";
        return "Very quiet — check mic level or position.";
    }

    private void SetTransientStatus(string message)
    {
        StatusSubtitle = message;
        if (_statusResetTimer is not null)
        {
            _statusResetTimer.Stop();
            _statusResetTimer.Start();
        }
    }

    private void OnMicMuteChanged(object? sender, bool muted)
        => RunOnUi(() => IsMicMuted = muted);

    private void RunOnUi(Action action)
    {
        if (_dispatcher is null || _dispatcher.CheckAccess())
            action();
        else
            _dispatcher.Invoke(action);
    }

    public void Dispose()
    {
        _statusResetTimer?.Stop();
        _audio.StopSpeakerTest();
        _audio.StopMicTest();
        _audio.MicMuteChanged -= OnMicMuteChanged;
    }
}
