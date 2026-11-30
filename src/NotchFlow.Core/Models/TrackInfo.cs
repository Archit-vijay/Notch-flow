namespace NotchFlow.Core.Models;

public enum PlatformTarget
{
    YouTubeMusic,
    YouTube,
    Spotify
}

public enum MediaSourceKind
{
    None,
    Spotify,
    YouTubeMusic,
    YouTube,
    OtherMedia
}

/// <summary>
/// Represents a quick-launch card in the Web Surfing dock (either one of the smart
/// app-or-web platforms or a user-added custom website shortcut).
/// </summary>
public record WebLauncherItem
{
    public string Id { get; init; } = string.Empty;
    public PlatformTarget? Platform { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string DomainLabel { get; init; } = string.Empty;
    public string AccentHex { get; init; } = "#FFFFFF";
    public bool IsDesktopAppInstalled { get; init; }
    public bool IsCustom { get; init; }

    public string Subtitle => IsDesktopAppInstalled
        ? "Opens desktop app"
        : DomainLabel;
}

/// <summary>
/// Unified snapshot of active OS media detected via Windows GSMTC.
/// </summary>
public record SystemMediaSnapshot
{
    public MediaSourceKind SourceKind { get; init; } = MediaSourceKind.None;
    public bool IsPlaying { get; init; }
    public bool IsPaused { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string AppId { get; init; } = string.Empty;
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public DateTimeOffset LastUpdatedTime { get; init; } = DateTimeOffset.UtcNow;
    public byte[]? ThumbnailBytes { get; init; }
}
