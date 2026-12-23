using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using NotchFlow.Core.Models;
using Windows.Foundation;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace NotchFlow.Services.Notifications;

/// <summary>
/// Reads, monitors, dismisses, and clears Windows toast notifications using
/// <see cref="UserNotificationListener"/>. Subscribes to push events when supported
/// (packaged / sparse-packaged apps) and transparently falls back to a lightweight
/// 2-second poll loop when unpackaged (where NotificationChanged throws 0x80070490).
/// Tracks dismissed IDs locally so notifications that Windows refuses to remove
/// from the Action Center stay cleared in NotchFlow until a new notice arrives.
/// </summary>
public sealed class SystemNotificationService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private const int MaxTrackedDismissedIds = 500;

    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NotchFlow", "Logs");

    private static readonly string DismissedStorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NotchFlow", "dismissed_notifications.json");

    private UserNotificationListener? _listener;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly ConcurrentDictionary<string, byte[]?> _logoCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _dismissedLock = new();
    private readonly HashSet<uint> _dismissedIds = [];
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;
    private bool _subscribedToPush;
    private string _lastSignature = string.Empty;
    private bool _disposed;

    public event EventHandler<IReadOnlyList<SystemNotificationItem>>? NotificationsUpdated;
    public event EventHandler<NotificationAccessState>? AccessStateChanged;

    public NotificationAccessState AccessState { get; private set; } = NotificationAccessState.Unknown;

    public SystemNotificationService()
    {
        LoadDismissedIds();
    }

    /// <summary>
    /// Must be called on the UI thread so Windows can display the consent prompt if needed.
    /// </summary>
    public async Task InitializeAsync()
    {
        if (_disposed) return;

        try
        {
            _listener ??= UserNotificationListener.Current;
            var status = await _listener.RequestAccessAsync();
            var mapped = MapAccessStatus(status);
            SetAccessState(mapped);

            if (mapped != NotificationAccessState.Allowed)
                return;

            TrySubscribePushEvents();
            await RefreshAsync(forceEmit: true);

            if (!_subscribedToPush)
                StartPollingLoop();
        }
        catch (COMException ex)
        {
            LogDiagnostic("InitializeAsync COMException", ex);
            SetAccessState(NotificationAccessState.Unavailable);
        }
        catch (Exception ex)
        {
            LogDiagnostic("InitializeAsync Exception", ex);
            SetAccessState(NotificationAccessState.Unavailable);
        }
    }

    public async Task RefreshAsync(bool forceEmit = false)
    {
        if (_disposed || _listener is null || AccessState != NotificationAccessState.Allowed)
            return;

        await _refreshLock.WaitAsync();
        try
        {
            await RefreshCoreAsync(forceEmit);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task DismissAsync(uint id)
        => await DismissManyAsync([id]);

    public async Task DismissManyAsync(IEnumerable<uint> ids)
    {
        if (_disposed) return;

        var idList = ids.Distinct().ToList();
        if (idList.Count == 0) return;

        await _refreshLock.WaitAsync();
        try
        {
            AddDismissedIds(idList);

            if (_listener is not null && AccessState == NotificationAccessState.Allowed)
            {
                foreach (var id in idList)
                {
                    try
                    {
                        _listener.RemoveNotification(id);
                    }
                    catch (Exception ex)
                    {
                        LogDiagnostic($"RemoveNotification({id}) failed", ex);
                    }
                }

                await RefreshCoreAsync(forceEmit: true);
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task ClearAllAsync()
    {
        if (_disposed) return;

        await _refreshLock.WaitAsync();
        try
        {
            if (_listener is null || AccessState != NotificationAccessState.Allowed)
                return;

            // Snapshot live OS notification IDs first and suppress them locally immediately
            // so even if Windows refuses bulk/foreign clearing unpackaged, they stay cleared.
            var snapshotIds = new List<uint>();
            try
            {
                var current = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
                snapshotIds.AddRange(current.Select(n => n.Id));
            }
            catch (Exception ex)
            {
                LogDiagnostic("ClearAllAsync pre-read failed", ex);
            }

            if (snapshotIds.Count > 0)
                AddDismissedIds(snapshotIds);

            try
            {
                _listener.ClearNotifications();
            }
            catch (Exception ex)
            {
                LogDiagnostic("ClearNotifications failed", ex);
            }

            // Fallback: try removing any IDs Windows left behind individually
            if (snapshotIds.Count > 0)
            {
                try
                {
                    var remaining = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
                    foreach (var n in remaining)
                    {
                        AddDismissedIds([n.Id]);
                        try
                        {
                            _listener.RemoveNotification(n.Id);
                        }
                        catch (Exception ex)
                        {
                            LogDiagnostic($"ClearAllAsync RemoveNotification({n.Id}) failed", ex);
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogDiagnostic("ClearAllAsync post-check failed", ex);
                }
            }

            await RefreshCoreAsync(forceEmit: true);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task RefreshCoreAsync(bool forceEmit)
    {
        if (_disposed || _listener is null || AccessState != NotificationAccessState.Allowed)
            return;

        try
        {
            var raw = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            var liveOsIds = raw.Select(n => n.Id).ToHashSet();

            // Prune dismissed IDs that Windows has already permanently removed
            PruneDismissedIdsNotIn(liveOsIds);

            var items = new List<SystemNotificationItem>(raw.Count);
            foreach (var n in raw)
            {
                if (IsDismissed(n.Id)) continue;
                try
                {
                    items.Add(await ConvertNotificationAsync(n));
                }
                catch
                {
                    // Skip malformed or simultaneously dismissed notification
                }
            }

            items.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));

            var signature = BuildSignature(items);
            if (forceEmit || !string.Equals(signature, _lastSignature, StringComparison.Ordinal))
            {
                _lastSignature = signature;
                NotificationsUpdated?.Invoke(this, items);
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            LogDiagnostic("RefreshCoreAsync UnauthorizedAccessException", ex);
            SetAccessState(NotificationAccessState.Denied);
        }
        catch (Exception ex)
        {
            LogDiagnostic("RefreshCoreAsync error", ex);
        }
    }

    private void TrySubscribePushEvents()
    {
        if (_listener is null || _subscribedToPush) return;
        try
        {
            _listener.NotificationChanged += OnNotificationChanged;
            _subscribedToPush = true;
        }
        catch
        {
            // Expected on unpackaged desktop builds (COMException 0x80070490); poll fallback handles updates
            _subscribedToPush = false;
        }
    }

    private void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
        => _ = RefreshAsync();

    private void StartPollingLoop()
    {
        if (_pollTask is not null) return;

        _pollCts = new CancellationTokenSource();
        var token = _pollCts.Token;

        _pollTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(PollInterval);
            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    if (AccessState != NotificationAccessState.Allowed)
                        break;
                    await RefreshAsync();
                }
            }
            catch (OperationCanceledException) { }
        }, token);
    }

    private async Task<SystemNotificationItem> ConvertNotificationAsync(UserNotification n)
    {
        string appName = string.Empty;
        string appId = string.Empty;

        try { appName = n.AppInfo?.DisplayInfo?.DisplayName ?? string.Empty; } catch { }
        try { appId = n.AppInfo?.AppUserModelId ?? string.Empty; } catch { }

        if (string.IsNullOrWhiteSpace(appName))
            appName = DeriveAppNameFromId(appId);

        var textLines = new List<string>();
        try
        {
            var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            if (binding is not null)
            {
                foreach (var el in binding.GetTextElements())
                {
                    if (!string.IsNullOrWhiteSpace(el.Text))
                        textLines.Add(el.Text.Trim());
                }
            }
        }
        catch { }

        var (title, body) = SplitToastTextElements(textLines);
        if (string.IsNullOrWhiteSpace(title))
            title = "New notification";

        byte[]? logoBytes = await GetCachedLogoBytesAsync(n, string.IsNullOrWhiteSpace(appId) ? appName : appId);

        return new SystemNotificationItem
        {
            Id = n.Id,
            AppName = appName,
            AppId = appId,
            Title = title,
            Body = body,
            Timestamp = n.CreationTime.ToLocalTime(),
            LogoBytes = logoBytes
        };
    }

    private async Task<byte[]?> GetCachedLogoBytesAsync(UserNotification n, string cacheKey)
    {
        if (!string.IsNullOrWhiteSpace(cacheKey) && _logoCache.TryGetValue(cacheKey, out var cached))
            return cached;

        byte[]? bytes = null;
        try
        {
            var logoRef = n.AppInfo?.DisplayInfo?.GetLogo(new Size(48, 48));
            if (logoRef is not null)
            {
                using var stream = await logoRef.OpenReadAsync();
                using var netStream = stream.AsStreamForRead();
                using var ms = new MemoryStream();
                await netStream.CopyToAsync(ms);
                if (ms.Length > 0)
                    bytes = ms.ToArray();
            }
        }
        catch { }

        if (!string.IsNullOrWhiteSpace(cacheKey))
            _logoCache[cacheKey] = bytes;

        return bytes;
    }

    private bool IsDismissed(uint id)
    {
        lock (_dismissedLock)
            return _dismissedIds.Contains(id);
    }

    private void AddDismissedIds(IEnumerable<uint> ids)
    {
        bool changed = false;
        lock (_dismissedLock)
        {
            foreach (var id in ids)
                changed |= _dismissedIds.Add(id);

            if (_dismissedIds.Count > MaxTrackedDismissedIds)
            {
                var trimmed = _dismissedIds.OrderDescending().Take(MaxTrackedDismissedIds).ToList();
                _dismissedIds.Clear();
                foreach (var id in trimmed)
                    _dismissedIds.Add(id);
                changed = true;
            }
        }

        if (changed)
            SaveDismissedIds();
    }

    private void PruneDismissedIdsNotIn(HashSet<uint> liveOsIds)
    {
        bool changed;
        lock (_dismissedLock)
            changed = _dismissedIds.RemoveWhere(id => !liveOsIds.Contains(id)) > 0;

        if (changed)
            SaveDismissedIds();
    }

    private void LoadDismissedIds()
    {
        try
        {
            if (!File.Exists(DismissedStorePath)) return;
            var json = File.ReadAllText(DismissedStorePath);
            var ids = JsonSerializer.Deserialize<List<uint>>(json);
            if (ids is null) return;

            lock (_dismissedLock)
            {
                foreach (var id in ids.Take(MaxTrackedDismissedIds))
                    _dismissedIds.Add(id);
            }
        }
        catch { }
    }

    private void SaveDismissedIds()
    {
        try
        {
            uint[] snapshot;
            lock (_dismissedLock)
                snapshot = [.. _dismissedIds];

            var dir = Path.GetDirectoryName(DismissedStorePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(DismissedStorePath, JsonSerializer.Serialize(snapshot));
        }
        catch { }
    }

    private static void LogDiagnostic(string context, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}: {ex.GetType().Name} (0x{ex.HResult:X8}) {ex.Message}{Environment.NewLine}";
            File.AppendAllText(Path.Combine(LogDir, "notifications.log"), line);
        }
        catch { }
    }

    internal static (string Title, string Body) SplitToastTextElements(IReadOnlyList<string> lines)
    {
        var nonEmpty = lines
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l.Trim())
            .ToList();

        if (nonEmpty.Count == 0)
            return (string.Empty, string.Empty);

        if (nonEmpty.Count == 1)
            return (nonEmpty[0], string.Empty);

        return (nonEmpty[0], string.Join(" · ", nonEmpty.Skip(1)));
    }

    internal static string DeriveAppNameFromId(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
            return "System";

        var tail = appId.Contains('\\')
            ? Path.GetFileNameWithoutExtension(appId)
            : appId.Split(['!', '_'])[0];

        var lastDot = tail.LastIndexOf('.');
        if (lastDot >= 0 && lastDot < tail.Length - 1)
            tail = tail[(lastDot + 1)..];

        return string.IsNullOrWhiteSpace(tail) ? "System" : tail;
    }

    private static string BuildSignature(IReadOnlyList<SystemNotificationItem> items)
    {
        if (items.Count == 0) return string.Empty;
        return string.Join("|", items.Select(i => $"{i.Id}:{i.Timestamp.ToUnixTimeSeconds()}:{i.Title}:{i.Body}"));
    }

    private static NotificationAccessState MapAccessStatus(UserNotificationListenerAccessStatus status)
        => status switch
        {
            UserNotificationListenerAccessStatus.Allowed => NotificationAccessState.Allowed,
            UserNotificationListenerAccessStatus.Denied => NotificationAccessState.Denied,
            _ => NotificationAccessState.Unknown
        };

    private void SetAccessState(NotificationAccessState next)
    {
        if (AccessState == next) return;
        AccessState = next;
        AccessStateChanged?.Invoke(this, next);
    }

    public void Dispose()
    {
        _disposed = true;
        _pollCts?.Cancel();
        if (_subscribedToPush && _listener is not null)
        {
            try { _listener.NotificationChanged -= OnNotificationChanged; } catch { }
        }
        _pollCts?.Dispose();
        _refreshLock.Dispose();
    }
}
