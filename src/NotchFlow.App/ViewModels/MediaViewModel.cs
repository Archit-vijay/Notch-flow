using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NotchFlow.Core.Models;
using NotchFlow.Services.Media;

namespace NotchFlow.App.ViewModels;

public partial class MediaViewModel : ObservableObject, IDisposable
{
    private readonly SystemMediaBridge _gsmtc;
    private readonly PlatformLauncherService _launcher;
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;
    private readonly DispatcherTimer _idleGraceTimer;
    private readonly DispatcherTimer _progressTickTimer;

    private TimeSpan _duration;
    private SystemMediaSnapshot _latestSnapshot = new();

    // Wait 8s after pause/stop before fading collapsed resting pill back to idle Pixel Cat and hiding Now Playing tab
    public static readonly TimeSpan IdleReturnGraceDelay = TimeSpan.FromSeconds(8);

    // ── Web Surfing Launchers ──────────────────────────────────────────────
    public ObservableCollection<WebLauncherItem> BuiltInPlatforms { get; } = [];
    public ObservableCollection<WebLauncherItem> CustomSites { get; } = [];

    [ObservableProperty]
    private bool _isAddSiteOpen;

    [ObservableProperty]
    private string _newSiteName = string.Empty;

    [ObservableProperty]
    private string _newSiteUrl = string.Empty;

    [ObservableProperty]
    private string _addSiteError = string.Empty;

    // ── Now Playing State (Strictly YT Music / YouTube / Spotify via GSMTC) ─
    [ObservableProperty]
    private MediaSourceKind _activeSourceKind = MediaSourceKind.None;

    [ObservableProperty]
    private string _sourceLabel = string.Empty;

    [ObservableProperty]
    private string _currentTrackTitle = string.Empty;

    [ObservableProperty]
    private string _currentArtist = string.Empty;

    [ObservableProperty]
    private string _pillDisplayTitle = string.Empty;

    [ObservableProperty]
    private ImageSource? _activeCoverImage;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private bool _isPaused;

    /// <summary>
    /// True ONLY when YT Music, YouTube, or Spotify is actively playing (or within the 8s pause/stop grace delay).
    /// Controls both the resting pill crossfade and visibility of the Now Playing dock tab.
    /// </summary>
    [ObservableProperty]
    private bool _showMediaPill;

    [ObservableProperty]
    private bool _isYouTubePill;

    [ObservableProperty]
    private double _playbackProgress; // 0-100

    [ObservableProperty]
    private string _positionText = "0:00";

    [ObservableProperty]
    private string _remainingTimeText = "-0:00";

    public MediaViewModel(SystemMediaBridge gsmtc, PlatformLauncherService launcher)
    {
        _gsmtc = gsmtc;
        _launcher = launcher;

        _gsmtc.MediaUpdated += OnExternalMediaUpdated;

        _idleGraceTimer = new DispatcherTimer { Interval = IdleReturnGraceDelay };
        _idleGraceTimer.Tick += (_, _) =>
        {
            _idleGraceTimer.Stop();
            if (!IsPlaying)
            {
                ShowMediaPill = false;
                ActiveSourceKind = MediaSourceKind.None;
                ActiveCoverImage = null;
                IsYouTubePill = false;
            }
        };

        _progressTickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _progressTickTimer.Tick += (_, _) => InterpolateProgressTick();

        RefreshLaunchers();
    }

    public void RefreshLaunchers()
    {
        BuiltInPlatforms.Clear();
        foreach (var item in _launcher.GetBuiltInLaunchers())
            BuiltInPlatforms.Add(item);

        CustomSites.Clear();
        foreach (var custom in _launcher.LoadCustomSites())
            CustomSites.Add(custom);
    }

    // ── Web Surfing Commands ───────────────────────────────────────────────

    [RelayCommand]
    private void LaunchPlatform(WebLauncherItem? item)
    {
        if (item is null) return;
        _launcher.Launch(item);
    }

    [RelayCommand]
    private void OpenAddSite()
    {
        AddSiteError = string.Empty;
        NewSiteName = string.Empty;
        NewSiteUrl = string.Empty;
        IsAddSiteOpen = true;
    }

    [RelayCommand]
    private void CloseAddSite()
    {
        IsAddSiteOpen = false;
        AddSiteError = string.Empty;
    }

    [RelayCommand]
    private void SaveCustomSite()
    {
        var name = NewSiteName.Trim();
        var url = NewSiteUrl.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url))
        {
            AddSiteError = "Enter both a name and URL.";
            return;
        }

        var normalized = PlatformLauncherService.NormalizeWebUrl(url);
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out _))
        {
            AddSiteError = "Enter a valid website address.";
            return;
        }

        var item = new WebLauncherItem
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = name,
            Url = normalized,
            DomainLabel = PlatformLauncherService.ExtractDomain(normalized),
            AccentHex = "#60A5FA",
            IsCustom = true
        };

        CustomSites.Add(item);
        _launcher.SaveCustomSites(CustomSites);
        IsAddSiteOpen = false;
        AddSiteError = string.Empty;
    }

    [RelayCommand]
    private void RemoveCustomSite(WebLauncherItem? item)
    {
        if (item is null || !item.IsCustom) return;
        CustomSites.Remove(item);
        _launcher.SaveCustomSites(CustomSites);
    }

    // ── Now Playing Transport Controls ─────────────────────────────────────

    [RelayCommand]
    private Task TogglePlaybackAsync() => _gsmtc.SendPlayPauseAsync();

    [RelayCommand]
    private Task NextAsync() => _gsmtc.SendNextAsync();

    [RelayCommand]
    private Task PreviousAsync() => _gsmtc.SendPreviousAsync();

    public async Task SeekToFractionAsync(double fraction)
    {
        if (_duration <= TimeSpan.Zero) return;
        var target = TimeSpan.FromSeconds(_duration.TotalSeconds * Math.Clamp(fraction, 0.0, 1.0));
        await _gsmtc.TrySeekAsync(target);
        _dispatcher.Invoke(() => UpdateTimestampDisplay(target));
    }

    // ── Windows GSMTC Listener ─────────────────────────────────────────────

    public static bool IsSupportedNowPlayingSource(MediaSourceKind kind)
        => kind is MediaSourceKind.Spotify or MediaSourceKind.YouTubeMusic or MediaSourceKind.YouTube;

    private void OnExternalMediaUpdated(object? sender, SystemMediaSnapshot snap)
    {
        _dispatcher.Invoke(() =>
        {
            if (!IsSupportedNowPlayingSource(snap.SourceKind))
            {
                if (IsPlaying || IsPaused)
                    UpdatePlaybackLifecycle(isPlaying: false, isPaused: false);
                return;
            }

            _latestSnapshot = snap;
            ActiveSourceKind = snap.SourceKind;
            IsYouTubePill = snap.SourceKind is MediaSourceKind.YouTube or MediaSourceKind.YouTubeMusic;

            SourceLabel = snap.SourceKind switch
            {
                MediaSourceKind.Spotify      => "Spotify",
                MediaSourceKind.YouTubeMusic => "YT Music",
                MediaSourceKind.YouTube      => "YouTube",
                _ => string.Empty
            };

            CurrentTrackTitle = string.IsNullOrWhiteSpace(snap.Title)
                ? SourceLabel
                : snap.Title;
            CurrentArtist = string.IsNullOrWhiteSpace(snap.Artist)
                ? SourceLabel
                : snap.Artist;

            PillDisplayTitle = snap.SourceKind == MediaSourceKind.YouTube
                ? "YouTube Playing"
                : CurrentTrackTitle;

            _duration = snap.Duration;
            UpdateTimestampDisplay(GetInterpolatedPosition(snap));

            if (snap.ThumbnailBytes is { Length: > 0 })
            {
                var bmp = DecodeThumbnail(snap.ThumbnailBytes);
                if (bmp is not null) ActiveCoverImage = bmp;
            }
            else if (!ShowMediaPill)
            {
                ActiveCoverImage = null;
            }

            UpdatePlaybackLifecycle(snap.IsPlaying, snap.IsPaused);
        });
    }

    private void UpdatePlaybackLifecycle(bool isPlaying, bool isPaused)
    {
        IsPlaying = isPlaying;
        IsPaused = isPaused;

        if (isPlaying)
        {
            _idleGraceTimer.Stop();
            ShowMediaPill = true;
            if (!_progressTickTimer.IsEnabled)
                _progressTickTimer.Start();
        }
        else
        {
            _progressTickTimer.Stop();
            if (ShowMediaPill)
            {
                _idleGraceTimer.Stop();
                _idleGraceTimer.Start();
            }
        }
    }

    private void InterpolateProgressTick()
    {
        if (!IsPlaying || _duration <= TimeSpan.Zero) return;
        UpdateTimestampDisplay(GetInterpolatedPosition(_latestSnapshot));
    }

    private static TimeSpan GetInterpolatedPosition(SystemMediaSnapshot snap)
    {
        if (!snap.IsPlaying)
            return snap.Position;

        var elapsed = DateTimeOffset.UtcNow - snap.LastUpdatedTime;
        var pos = snap.Position + (elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero);
        return snap.Duration > TimeSpan.Zero && pos > snap.Duration ? snap.Duration : pos;
    }

    private void UpdateTimestampDisplay(TimeSpan pos)
    {
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        PositionText = FormatTime(pos);

        if (_duration > TimeSpan.Zero)
        {
            var clamped = pos > _duration ? _duration : pos;
            var rem = _duration - clamped;
            RemainingTimeText = "-" + FormatTime(rem);
            PlaybackProgress = Math.Clamp(clamped.TotalSeconds / _duration.TotalSeconds * 100.0, 0.0, 100.0);
        }
        else
        {
            RemainingTimeText = "-0:00";
            PlaybackProgress = 0;
        }
    }

    private static ImageSource? DecodeThumbnail(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatTime(TimeSpan t)
        => t.Hours > 0 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    public void Dispose()
    {
        _idleGraceTimer.Stop();
        _progressTickTimer.Stop();
        _gsmtc.MediaUpdated -= OnExternalMediaUpdated;
    }
}
