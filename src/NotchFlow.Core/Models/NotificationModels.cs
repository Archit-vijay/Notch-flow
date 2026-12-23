namespace NotchFlow.Core.Models;

public enum NotificationAccessState
{
    Unknown,
    Allowed,
    Denied,
    Unavailable
}

/// <summary>
/// Snapshot of a single Windows toast notification retrieved via UserNotificationListener.
/// </summary>
public record SystemNotificationItem
{
    public uint Id { get; init; }
    public string AppName { get; init; } = string.Empty;
    public string AppId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public byte[]? LogoBytes { get; init; }
}
