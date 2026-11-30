using System.Diagnostics;
using System.IO;
using NotchFlow.Core.Models;
using Windows.Media.Control;

namespace NotchFlow.Services.Media;

/// <summary>
/// Event-driven Windows GSMTC (GlobalSystemMediaTransportControlsSessionManager) bridge.
/// Monitors system-wide media playback (Spotify Desktop App, Chrome/Edge/Brave/Firefox YouTube videos, etc.)
/// with 0% idle polling and dispatches remote transport controls.
/// </summary>
public sealed class SystemMediaBridge : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession?        _activeSession;
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private bool _disposed;

    public event EventHandler<SystemMediaSnapshot>? MediaUpdated;

    public SystemMediaSnapshot Current { get; private set; } = new();

    public async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnSessionsChanged;
            _manager.SessionsChanged       += OnSessionsChanged;
            await RefreshSnapshotAsync();
        }
        catch
        {
            // OS does not support SMTC or service unavailable
        }
    }

    public async Task SendPlayPauseAsync()
    {
        if (_activeSession is null) return;
        try
        {
            var info = _activeSession.GetPlaybackInfo();
            if (info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                await _activeSession.TryPauseAsync();
            else
                await _activeSession.TryPlayAsync();
        }
        catch { }
    }

    public async Task SendStopAsync()
    {
        if (_activeSession is null) return;
        try
        {
            // TryStopAsync stops cleanly if supported; fall back to Pause so YouTube/Spotify stops playing immediately
            var stopped = await _activeSession.TryStopAsync();
            if (!stopped)
                await _activeSession.TryPauseAsync();
        }
        catch { }
    }

    public async Task TrySeekAsync(TimeSpan position)
    {
        if (_activeSession is null) return;
        try { await _activeSession.TryChangePlaybackPositionAsync(Math.Max(0, position.Ticks)); } catch { }
    }

    public async Task SendNextAsync()
    {
        if (_activeSession is null) return;
        try { await _activeSession.TrySkipNextAsync(); } catch { }
    }

    public async Task SendPreviousAsync()
    {
        if (_activeSession is null) return;
        try { await _activeSession.TrySkipPreviousAsync(); } catch { }
    }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args)
        => _ = RefreshSnapshotAsync();

    private void OnSessionPropertyChanged(GlobalSystemMediaTransportControlsSession sender, object args)
        => _ = RefreshSnapshotAsync();

    public async Task RefreshSnapshotAsync()
    {
        if (_disposed || _manager is null) return;

        await _updateLock.WaitAsync();
        try
        {
            var sessions = _manager.GetSessions();
            GlobalSystemMediaTransportControlsSession? chosen = null;

            // Prefer actively playing non-NotchFlow sessions; fall back to current session
            var preferredCurrent = _manager.GetCurrentSession();
            if (preferredCurrent is not null && !IsNotchFlowSession(preferredCurrent))
            {
                var status = preferredCurrent.GetPlaybackInfo().PlaybackStatus;
                if (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    chosen = preferredCurrent;
            }

            if (chosen is null)
            {
                foreach (var s in sessions)
                {
                    if (IsNotchFlowSession(s)) continue;
                    if (s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    {
                        chosen = s;
                        break;
                    }
                }
            }

            if (chosen is null && preferredCurrent is not null && !IsNotchFlowSession(preferredCurrent))
                chosen = preferredCurrent;

            AttachActiveSession(chosen);

            if (chosen is null)
            {
                EmitIfChanged(new SystemMediaSnapshot { SourceKind = MediaSourceKind.None });
                return;
            }

            var pb = chosen.GetPlaybackInfo();
            var isPlaying = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var isPaused  = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;

            if (!isPlaying && !isPaused)
            {
                EmitIfChanged(new SystemMediaSnapshot { SourceKind = MediaSourceKind.None });
                return;
            }

            var props = await chosen.TryGetMediaPropertiesAsync();
            var timeline = chosen.GetTimelineProperties();
            var appId = chosen.SourceAppUserModelId ?? string.Empty;
            var kind = ClassifySession(appId, props?.Title ?? "", props?.Artist ?? "", props?.AlbumTitle ?? "");

            byte[]? thumbBytes = null;
            if (props?.Thumbnail is not null)
            {
                try
                {
                    using var stream = await props.Thumbnail.OpenReadAsync();
                    using var netStream = stream.AsStreamForRead();
                    using var ms = new MemoryStream();
                    await netStream.CopyToAsync(ms);
                    thumbBytes = ms.ToArray();
                }
                catch { }
            }

            var snapshot = new SystemMediaSnapshot
            {
                SourceKind      = kind,
                IsPlaying       = isPlaying,
                IsPaused        = isPaused,
                Title           = props?.Title ?? string.Empty,
                Artist          = props?.Artist ?? string.Empty,
                AppId           = appId,
                Position        = timeline.Position,
                Duration        = timeline.EndTime > timeline.StartTime ? timeline.EndTime - timeline.StartTime : TimeSpan.Zero,
                LastUpdatedTime = timeline.LastUpdatedTime != default ? timeline.LastUpdatedTime : DateTimeOffset.UtcNow,
                ThumbnailBytes  = thumbBytes
            };

            EmitIfChanged(snapshot);
        }
        catch { }
        finally
        {
            _updateLock.Release();
        }
    }

    private void AttachActiveSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (ReferenceEquals(_activeSession, session)) return;

        if (_activeSession is not null)
        {
            try
            {
                _activeSession.MediaPropertiesChanged    -= OnSessionPropertyChanged;
                _activeSession.PlaybackInfoChanged       -= OnSessionPropertyChanged;
                _activeSession.TimelinePropertiesChanged -= OnSessionPropertyChanged;
            }
            catch { }
        }

        _activeSession = session;

        if (_activeSession is not null)
        {
            _activeSession.MediaPropertiesChanged    += OnSessionPropertyChanged;
            _activeSession.PlaybackInfoChanged       += OnSessionPropertyChanged;
            _activeSession.TimelinePropertiesChanged += OnSessionPropertyChanged;
        }
    }

    internal static MediaSourceKind ClassifySession(string appId, string title, string artist, string albumTitle)
    {
        var a = appId.ToLowerInvariant();
        if (a.Contains("spotify"))
            return MediaSourceKind.Spotify;

        if ((a.Contains("youtube") && a.Contains("music")) || a.Contains("ytmusic") || a.Contains("ytm"))
            return MediaSourceKind.YouTubeMusic;

        if (a.Contains("youtube"))
            return MediaSourceKind.YouTube;

        bool isBrowser = a.Contains("chrome") || a.Contains("msedge") || a.Contains("edge")
                      || a.Contains("firefox") || a.Contains("brave") || a.Contains("opera")
                      || a.Contains("vivaldi") || a.Contains("arc");

        if (isBrowser)
        {
            if (albumTitle.Contains("spotify", StringComparison.OrdinalIgnoreCase) ||
                artist.Contains("spotify", StringComparison.OrdinalIgnoreCase))
            {
                return MediaSourceKind.Spotify;
            }

            if (albumTitle.Contains("youtube music", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("youtube music", StringComparison.OrdinalIgnoreCase) ||
                HasOpenBrowserWindowMatching("- YouTube Music", title))
            {
                return MediaSourceKind.YouTubeMusic;
            }

            // Reject explicit non-target media websites cleanly
            string[] excludedSites =
            [
                "twitch", "netflix", "soundcloud", "prime video", "disney",
                "crunchyroll", "hotstar", "vimeo", "tiktok", "instagram", "twitter"
            ];
            if (excludedSites.Any(s =>
                albumTitle.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                artist.Contains(s, StringComparison.OrdinalIgnoreCase)))
            {
                return MediaSourceKind.OtherMedia;
            }

            if (albumTitle.Contains("youtube", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("youtube", StringComparison.OrdinalIgnoreCase) ||
                HasOpenBrowserWindowMatching("- YouTube", title) ||
                string.IsNullOrWhiteSpace(albumTitle))
            {
                return MediaSourceKind.YouTube;
            }
        }

        return MediaSourceKind.OtherMedia;
    }

    private static bool HasOpenBrowserWindowMatching(string siteSuffix, string mediaTitle)
    {
        try
        {
            string[] browserNames = ["chrome", "msedge", "firefox", "brave", "opera", "vivaldi"];
            foreach (var name in browserNames)
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    var winTitle = proc.MainWindowTitle;
                    if (string.IsNullOrEmpty(winTitle)) continue;

                    if (winTitle.Contains(siteSuffix, StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrEmpty(mediaTitle) ||
                         winTitle.Contains(mediaTitle[..Math.Min(mediaTitle.Length, 16)], StringComparison.OrdinalIgnoreCase) ||
                         winTitle.EndsWith(siteSuffix, StringComparison.OrdinalIgnoreCase)))
                    {
                        return true;
                    }
                }
            }
        }
        catch { }
        return false;
    }

    private static bool IsNotchFlowSession(GlobalSystemMediaTransportControlsSession session)
        => (session.SourceAppUserModelId ?? string.Empty).Contains("NotchFlow", StringComparison.OrdinalIgnoreCase);

    private void EmitIfChanged(SystemMediaSnapshot next)
    {
        Current = next;
        MediaUpdated?.Invoke(this, next);
    }

    public void Dispose()
    {
        _disposed = true;
        AttachActiveSession(null);
        if (_manager is not null)
        {
            try
            {
                _manager.CurrentSessionChanged -= OnSessionsChanged;
                _manager.SessionsChanged       -= OnSessionsChanged;
            }
            catch { }
        }
        _updateLock.Dispose();
    }
}
