using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NotchFlow.Core.Enums;
using NotchFlow.Services.AI;
using NotchFlow.Services.Audio;
using NotchFlow.Services.Conversion;

namespace NotchFlow.App.ViewModels;

public partial class NotchViewModel : ObservableObject, IDisposable
{
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;
    private readonly SystemAudioService _audio;
    private readonly AiAssistantService _ai;
    private bool _syncingAudioProp;

    public MediaViewModel Media { get; }
    public NotificationViewModel Notifications { get; }
    public CallCheckViewModel CallCheck { get; }
    public AiAssistantService AiService => _ai;

    [ObservableProperty]
    private double _width = 216;

    [ObservableProperty]
    private double _height = 34;

    [ObservableProperty]
    private double _cornerRadius = 17;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private NotchState _currentState = NotchState.Resting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWebSurfingTab))]
    [NotifyPropertyChangedFor(nameof(IsNotificationsTab))]
    [NotifyPropertyChangedFor(nameof(IsMediaTab))]
    [NotifyPropertyChangedFor(nameof(IsAiTab))]
    [NotifyPropertyChangedFor(nameof(IsConverterTab))]
    [NotifyPropertyChangedFor(nameof(IsToolsTab))]
    [NotifyPropertyChangedFor(nameof(IsCallCheckTab))]
    private WidgetTab _activeTab = WidgetTab.WebSurfing;

    public bool IsWebSurfingTab    => ActiveTab == WidgetTab.WebSurfing;
    public bool IsNotificationsTab => ActiveTab == WidgetTab.Notifications;
    public bool IsMediaTab         => ActiveTab == WidgetTab.Media;
    public bool IsAiTab            => ActiveTab == WidgetTab.AI;
    public bool IsConverterTab     => ActiveTab == WidgetTab.Converter;
    public bool IsToolsTab         => ActiveTab == WidgetTab.Tools;
    public bool IsCallCheckTab     => ActiveTab == WidgetTab.CallCheck;

    // ── System Audio (real hardware state) ─────────────────────────────────
    [ObservableProperty]
    private bool _isMicMuted;

    [ObservableProperty]
    private double _systemVolume = 50;

    [ObservableProperty]
    private string _networkStatus = "Online";

    [ObservableProperty]
    private string _clipboardSnippet = "Clipboard is empty";

    // ── AI HUD Properties ──────────────────────────────────────────────────
    [ObservableProperty]
    private string _aiPromptText = string.Empty;

    [ObservableProperty]
    private AiProvider _selectedAiProvider = AiProvider.Gemini;

    [ObservableProperty]
    private string _selectedAiProviderName = "Gemini 2.5 Flash";

    [ObservableProperty]
    private string _aiResponsePreview = "Ask anything, paste from clipboard, or configure your API key in Settings.";

    [ObservableProperty]
    private bool _isAiBusy;

    // ── File Converter Properties ──────────────────────────────────────────
    [ObservableProperty]
    private string _converterFilePath = string.Empty;

    [ObservableProperty]
    private string _converterFileName = string.Empty;

    [ObservableProperty]
    private string _converterFileSize = string.Empty;

    [ObservableProperty]
    private bool _hasConverterFile;

    [ObservableProperty]
    private bool _isConverting;

    [ObservableProperty]
    private string _converterStatus = "Drop any image, markdown, JSON, audio or video file";

    [ObservableProperty]
    private string _lastConvertedOutputPath = string.Empty;

    [ObservableProperty]
    private bool _hasConvertedOutput;

    public ObservableCollection<string> ConverterTargets { get; } = [];

    public NotchViewModel(
        MediaViewModel media,
        NotificationViewModel notifications,
        CallCheckViewModel callCheck,
        SystemAudioService audio,
        AiAssistantService ai)
    {
        Media         = media;
        Notifications = notifications;
        CallCheck     = callCheck;
        _audio        = audio;
        _ai           = ai;

        Media.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(MediaViewModel.ShowMediaPill))
            {
                if (!Media.ShowMediaPill && ActiveTab == WidgetTab.Media)
                    ActiveTab = WidgetTab.WebSurfing;
                else if (Media.ShowMediaPill && !IsExpanded && ActiveTab == WidgetTab.WebSurfing)
                    ActiveTab = WidgetTab.Media;
            }
        };

        // Initialize real audio hardware state
        _syncingAudioProp = true;
        SystemVolume = _audio.OutputVolumePercent;
        IsMicMuted   = _audio.IsMicMuted;
        _syncingAudioProp = false;

        _audio.OutputVolumeChanged += (s, v) => _dispatcher.Invoke(() =>
        {
            _syncingAudioProp = true;
            SystemVolume = v;
            _syncingAudioProp = false;
        });
        _audio.MicMuteChanged += (s, muted) => _dispatcher.Invoke(() =>
        {
            _syncingAudioProp = true;
            IsMicMuted = muted;
            _syncingAudioProp = false;
        });

        RefreshSystemStatus();
    }

    partial void OnSystemVolumeChanged(double value)
    {
        if (!_syncingAudioProp)
            _audio.OutputVolumePercent = value;
    }

    public void RefreshSystemStatus()
    {
        NetworkStatus = NetworkInterface.GetIsNetworkAvailable() ? "Network Online" : "Offline";
        try
        {
            if (Clipboard.ContainsText())
            {
                var txt = Clipboard.GetText().Trim().Replace("\r", " ").Replace("\n", " ");
                ClipboardSnippet = txt.Length > 48 ? txt[..48] + "…" : txt;
            }
            else
            {
                ClipboardSnippet = "No text in clipboard";
            }
        }
        catch { }
    }

    [RelayCommand]
    public void Expand()
    {
        if (IsExpanded) return;
        IsExpanded   = true;
        CurrentState = NotchState.Expanded;
        Width        = 540;
        Height       = 244;
        CornerRadius = 24;
        RefreshSystemStatus();
    }

    [RelayCommand]
    public void Collapse()
    {
        if (!IsExpanded) return;
        IsExpanded   = false;
        CurrentState = NotchState.Resting;
        Width        = 216;
        Height       = 34;
        CornerRadius = 17;
    }

    [RelayCommand]
    public void SelectTab(WidgetTab tab)
    {
        ActiveTab = tab;
        if (tab == WidgetTab.Tools)
            RefreshSystemStatus();
        else if (tab == WidgetTab.Notifications)
            _ = Notifications.RefreshIfAllowedAsync();
        else if (tab == WidgetTab.CallCheck)
            CallCheck.RefreshDevices();
    }

    [RelayCommand]
    public void ToggleMicMute()
    {
        IsMicMuted = _audio.ToggleMicMute();
    }

    [RelayCommand]
    public void OpenWifiSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:network-wifi") { UseShellExecute = true }); } catch { }
    }

    [RelayCommand]
    public void OpenBluetoothSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); } catch { }
    }

    // ── AI Commands ────────────────────────────────────────────────────────

    [RelayCommand]
    public void CycleAiProvider()
    {
        SelectedAiProvider = SelectedAiProvider switch
        {
            AiProvider.Gemini => AiProvider.OpenAI,
            AiProvider.OpenAI => AiProvider.Claude,
            AiProvider.Claude => AiProvider.Ollama,
            _                 => AiProvider.Gemini
        };
        SelectedAiProviderName = SelectedAiProvider switch
        {
            AiProvider.Gemini => "Gemini 2.5 Flash",
            AiProvider.OpenAI => "GPT-4o mini",
            AiProvider.Claude => "Claude 3.5 Sonnet",
            _                 => "Ollama (Local)"
        };
    }

    [RelayCommand]
    public void PasteClipboardToAi()
    {
        try
        {
            if (Clipboard.ContainsText())
                AiPromptText = Clipboard.GetText().Trim();
        }
        catch { }
    }

    [RelayCommand]
    public async Task ExplainClipboardAsync()
    {
        try
        {
            if (!Clipboard.ContainsText())
            {
                AiResponsePreview = "Clipboard does not contain text to explain.";
                return;
            }
            var text = Clipboard.GetText().Trim();
            AiPromptText = $"Explain concisely:\n{text}";
            await AskAiAsync();
        }
        catch { }
    }

    [RelayCommand]
    public async Task AskAiAsync()
    {
        if (string.IsNullOrWhiteSpace(AiPromptText) || IsAiBusy) return;
        var prompt = AiPromptText.Trim();
        IsAiBusy = true;
        AiResponsePreview = $"Thinking ({SelectedAiProviderName})…";
        try
        {
            var answer = await _ai.AskAsync(SelectedAiProvider, prompt);
            AiResponsePreview = answer;
            AiPromptText = string.Empty;
        }
        catch (Exception ex)
        {
            AiResponsePreview = $"Error: {ex.Message}";
        }
        finally
        {
            IsAiBusy = false;
        }
    }

    [RelayCommand]
    public void CopyAiResponse()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(AiResponsePreview))
                Clipboard.SetText(AiResponsePreview);
        }
        catch { }
    }

    // ── Converter Commands ─────────────────────────────────────────────────

    public void StageConverterFile(string filePath)
    {
        if (!File.Exists(filePath)) return;

        var info = new FileInfo(filePath);
        ConverterFilePath = filePath;
        ConverterFileName = info.Name;
        ConverterFileSize = info.Length >= 1024 * 1024
            ? $"{info.Length / (1024.0 * 1024.0):F1} MB"
            : $"{Math.Max(1, info.Length / 1024)} KB";

        HasConverterFile        = true;
        HasConvertedOutput      = false;
        LastConvertedOutputPath = string.Empty;

        ConverterTargets.Clear();
        var targets = FileConverterService.GetSupportedTargets(filePath);
        foreach (var t in targets) ConverterTargets.Add(t);

        ConverterStatus = targets.Count > 0
            ? $"Choose output format ({targets.Count} available)"
            : $"No local converter available for {info.Extension}";
    }

    [RelayCommand]
    public async Task ConvertToAsync(string? targetFormat)
    {
        if (string.IsNullOrWhiteSpace(targetFormat) || !HasConverterFile || IsConverting) return;

        IsConverting    = true;
        ConverterStatus = $"Converting to {targetFormat}…";
        try
        {
            var (ok, outPath, message) = await FileConverterService.ConvertAsync(ConverterFilePath, targetFormat);
            ConverterStatus         = message;
            HasConvertedOutput      = ok;
            LastConvertedOutputPath = outPath;
        }
        finally
        {
            IsConverting = false;
        }
    }

    [RelayCommand]
    public void ClearConverterFile()
    {
        HasConverterFile        = false;
        HasConvertedOutput      = false;
        ConverterFilePath       = string.Empty;
        ConverterFileName       = string.Empty;
        ConverterFileSize       = string.Empty;
        LastConvertedOutputPath = string.Empty;
        ConverterTargets.Clear();
        ConverterStatus = "Drop any image, markdown, JSON, audio or video file";
    }

    [RelayCommand]
    public void OpenConvertedOutput()
    {
        try
        {
            if (File.Exists(LastConvertedOutputPath))
                Process.Start("explorer.exe", $"/select,\"{LastConvertedOutputPath}\"");
        }
        catch { }
    }

    public void Dispose()
    {
        Media.Dispose();
        Notifications.Dispose();
        CallCheck.Dispose();
        _audio.Dispose();
        _ai.Dispose();
    }
}
