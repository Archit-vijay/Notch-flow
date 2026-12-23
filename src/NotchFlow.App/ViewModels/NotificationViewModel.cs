using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NotchFlow.Core.Models;
using NotchFlow.Services.Notifications;

namespace NotchFlow.App.ViewModels;

public partial class NotificationEntryViewModel : ObservableObject
{
    public uint Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public bool HasBody => !string.IsNullOrWhiteSpace(Body);
    public string TimeText { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isRead;
}

public partial class NotificationGroupViewModel : ObservableObject
{
    public string AppKey { get; init; } = string.Empty;
    public string AppName { get; init; } = string.Empty;
    public string LatestTitle { get; init; } = string.Empty;
    public string LatestBody { get; init; } = string.Empty;
    public bool HasLatestBody => !string.IsNullOrWhiteSpace(LatestBody);
    public string LatestTimeText { get; init; } = string.Empty;

    public ImageSource? AppLogo { get; init; }
    public bool HasLogo => AppLogo is not null;

    public string BadgeLabel { get; init; } = "?";
    public Brush BadgeBackground { get; init; } = Brushes.DimGray;
    public Brush BadgeForeground { get; init; } = Brushes.White;

    public ObservableCollection<NotificationEntryViewModel> Items { get; } = [];

    public int TotalCount => Items.Count;
    public bool HasMultipleItems => Items.Count > 1;
    public int AdditionalCount => Math.Max(0, Items.Count - 1);
    public bool HasAdditional => AdditionalCount > 0;
    public string AdditionalText => $"+{AdditionalCount}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread))]
    private int _unreadCount;

    public bool HasUnread => UnreadCount > 0;
    public string DismissButtonTooltip => TotalCount > 1
        ? $"Clear {AppName} notifications"
        : "Clear notification";

    [ObservableProperty]
    private bool _isExpanded;

    public void RecalculateUnread()
    {
        UnreadCount = Items.Count(i => !i.IsRead);
    }

    public void NotifyItemCountsChanged()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(HasMultipleItems));
        OnPropertyChanged(nameof(AdditionalCount));
        OnPropertyChanged(nameof(HasAdditional));
        OnPropertyChanged(nameof(AdditionalText));
        RecalculateUnread();
    }
}

public partial class NotificationViewModel : ObservableObject, IDisposable
{
    private readonly SystemNotificationService? _service;
    private readonly Func<IReadOnlyList<uint>, Task> _dismissManyAction;
    private readonly Func<Task> _clearAllAction;
    private readonly Dispatcher? _dispatcher;

    private readonly HashSet<uint> _readIds = [];
    private readonly HashSet<string> _expandedAppKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ImageSource?> _decodedLogos = new(StringComparer.OrdinalIgnoreCase);
    private List<SystemNotificationItem> _currentItems = [];

    public ObservableCollection<NotificationGroupViewModel> Groups { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotifications))]
    private int _totalCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread))]
    private int _unreadCount;

    public bool HasNotifications => TotalCount > 0;
    public bool HasUnread => UnreadCount > 0;

    [ObservableProperty]
    private string _summaryText = "0 notices";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsAllowAction))]
    [NotifyPropertyChangedFor(nameof(NeedsSettingsAction))]
    private NotificationAccessState _accessState = NotificationAccessState.Unknown;

    public bool NeedsAllowAction => AccessState == NotificationAccessState.Unknown;
    public bool NeedsSettingsAction => AccessState == NotificationAccessState.Denied;

    [ObservableProperty]
    private string _emptyTitle = "All caught up";

    [ObservableProperty]
    private string _emptySubtitle = "New Windows notifications will appear here.";

    public NotificationViewModel(SystemNotificationService service)
        : this(
            service,
            ids => service.DismissManyAsync(ids),
            () => service.ClearAllAsync(),
            Application.Current?.Dispatcher)
    {
    }

    internal NotificationViewModel(
        SystemNotificationService? service,
        Func<uint, Task> dismissAction,
        Func<Task> clearAllAction,
        Dispatcher? dispatcher = null)
        : this(
            service,
            async ids =>
            {
                foreach (var id in ids)
                    await dismissAction(id);
            },
            clearAllAction,
            dispatcher)
    {
    }

    internal NotificationViewModel(
        SystemNotificationService? service,
        Func<IReadOnlyList<uint>, Task> dismissManyAction,
        Func<Task> clearAllAction,
        Dispatcher? dispatcher = null)
    {
        _service = service;
        _dismissManyAction = dismissManyAction;
        _clearAllAction = clearAllAction;
        _dispatcher = dispatcher;

        if (_service is not null)
        {
            _service.NotificationsUpdated += OnNotificationsUpdated;
            _service.AccessStateChanged += OnAccessStateChanged;
            UpdateAccessUi(_service.AccessState);
        }
        else
        {
            UpdateAccessUi(NotificationAccessState.Allowed);
        }
    }

    public Task RefreshIfAllowedAsync()
        => _service is not null && AccessState == NotificationAccessState.Allowed
            ? _service.RefreshAsync()
            : Task.CompletedTask;

    [RelayCommand]
    public void ToggleGroup(NotificationGroupViewModel? group)
    {
        if (group is null) return;

        // Mark all notifications in this group as read on click
        bool anyMarked = false;
        foreach (var entry in group.Items)
        {
            if (_readIds.Add(entry.Id) || !entry.IsRead)
            {
                entry.IsRead = true;
                anyMarked = true;
            }
        }

        if (anyMarked)
        {
            group.RecalculateUnread();
            RecalculateTotals();
        }

        var nextExpanded = !group.IsExpanded;
        group.IsExpanded = nextExpanded;
        if (nextExpanded)
            _expandedAppKeys.Add(group.AppKey);
        else
            _expandedAppKeys.Remove(group.AppKey);
    }

    [RelayCommand]
    public async Task DismissNotificationAsync(NotificationEntryViewModel? entry)
    {
        if (entry is null) return;

        _readIds.Remove(entry.Id);
        _currentItems.RemoveAll(i => i.Id == entry.Id);
        ApplySnapshot(_currentItems);

        try { await _dismissManyAction([entry.Id]); } catch { }
    }

    [RelayCommand]
    public async Task DismissGroupAsync(NotificationGroupViewModel? group)
    {
        if (group is null || group.Items.Count == 0) return;

        var ids = group.Items.Select(i => i.Id).ToList();
        var idSet = ids.ToHashSet();
        _readIds.RemoveWhere(id => idSet.Contains(id));
        _expandedAppKeys.Remove(group.AppKey);
        _currentItems.RemoveAll(i => idSet.Contains(i.Id));
        ApplySnapshot(_currentItems);

        try { await _dismissManyAction(ids); } catch { }
    }

    [RelayCommand]
    public async Task ClearAllAsync()
    {
        _currentItems.Clear();
        _readIds.Clear();
        _expandedAppKeys.Clear();
        Groups.Clear();
        RecalculateTotals();

        try { await _clearAllAction(); } catch { }
    }

    [RelayCommand]
    public Task RequestPermissionAsync()
        => _service is not null ? _service.InitializeAsync() : Task.CompletedTask;

    [RelayCommand]
    public void OpenNotificationSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true });
        }
        catch { }
    }

    private void OnNotificationsUpdated(object? sender, IReadOnlyList<SystemNotificationItem> items)
        => RunOnUi(() => ApplySnapshot(items));

    private void OnAccessStateChanged(object? sender, NotificationAccessState state)
        => RunOnUi(() => UpdateAccessUi(state));

    internal void ApplySnapshot(IReadOnlyList<SystemNotificationItem> items)
    {
        _currentItems = items.OrderByDescending(i => i.Timestamp).ToList();

        // Prune stale read IDs that are no longer present
        var liveIds = _currentItems.Select(i => i.Id).ToHashSet();
        _readIds.RemoveWhere(id => !liveIds.Contains(id));

        var grouped = _currentItems
            .GroupBy(GetAppKey, StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                Key = g.Key,
                Ordered = g.OrderByDescending(i => i.Timestamp).ToList()
            })
            .OrderByDescending(g => g.Ordered[0].Timestamp)
            .ToList();

        var liveKeys = grouped.Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _expandedAppKeys.RemoveWhere(k => !liveKeys.Contains(k));

        Groups.Clear();
        foreach (var g in grouped)
        {
            var latest = g.Ordered[0];
            var (label, bgHex, fgHex) = ResolveAppBadge(latest.AppName);
            var logo = GetOrDecodeLogo(g.Key, g.Ordered.FirstOrDefault(i => i.LogoBytes is { Length: > 0 })?.LogoBytes);

            var groupVm = new NotificationGroupViewModel
            {
                AppKey = g.Key,
                AppName = latest.AppName,
                LatestTitle = latest.Title,
                LatestBody = latest.Body,
                LatestTimeText = latest.Timestamp.ToString("HH:mm"),
                AppLogo = logo,
                BadgeLabel = label,
                BadgeBackground = CreateFrozenBrush(bgHex, "#1F2230"),
                BadgeForeground = CreateFrozenBrush(fgHex, "#E4E4EA"),
                IsExpanded = _expandedAppKeys.Contains(g.Key)
            };

            foreach (var item in g.Ordered)
            {
                groupVm.Items.Add(new NotificationEntryViewModel
                {
                    Id = item.Id,
                    Title = item.Title,
                    Body = item.Body,
                    TimeText = item.Timestamp.ToString("HH:mm"),
                    IsRead = _readIds.Contains(item.Id)
                });
            }

            groupVm.RecalculateUnread();
            Groups.Add(groupVm);
        }

        RecalculateTotals();
    }

    private void RecalculateTotals()
    {
        int total = 0;
        int unread = 0;
        foreach (var g in Groups)
        {
            total += g.Items.Count;
            unread += g.UnreadCount;
        }

        TotalCount = total;
        UnreadCount = unread;
        SummaryText = FormatSummary(total, unread);
    }

    private void UpdateAccessUi(NotificationAccessState state)
    {
        AccessState = state;
        switch (state)
        {
            case NotificationAccessState.Allowed:
                EmptyTitle = "All caught up";
                EmptySubtitle = "New Windows notifications will appear here.";
                break;
            case NotificationAccessState.Denied:
                EmptyTitle = "Notification access is off";
                EmptySubtitle = "Enable notifications in Windows Settings to view alerts here.";
                break;
            case NotificationAccessState.Unavailable:
                EmptyTitle = "Listener unavailable";
                EmptySubtitle = "Windows notification listener could not be initialized on this system.";
                break;
            default:
                EmptyTitle = "Connect Windows notifications";
                EmptySubtitle = "Allow NotchFlow to display and clear your Windows notifications.";
                break;
        }
    }

    private ImageSource? GetOrDecodeLogo(string key, byte[]? bytes)
    {
        if (bytes is not { Length: > 0 })
            return _decodedLogos.TryGetValue(key, out var existing) ? existing : null;

        if (_decodedLogos.TryGetValue(key, out var cached) && cached is not null)
            return cached;

        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            _decodedLogos[key] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private void RunOnUi(Action action)
    {
        if (_dispatcher is null || _dispatcher.CheckAccess())
            action();
        else
            _dispatcher.Invoke(action);
    }

    internal static string GetAppKey(SystemNotificationItem item)
        => !string.IsNullOrWhiteSpace(item.AppName)
            ? item.AppName.Trim().ToLowerInvariant()
            : item.AppId.Trim().ToLowerInvariant();

    internal static string FormatSummary(int total, int unread)
    {
        if (total <= 0)
            return "0 notices";

        var noun = total == 1 ? "notice" : "notices";
        return $"{total} {noun} · {Math.Max(0, unread)} new";
    }

    internal static (string Label, string BgHex, string FgHex) ResolveAppBadge(string appName)
    {
        var name = (appName ?? string.Empty).Trim();
        var lower = name.ToLowerInvariant();

        if (lower.Contains("whatsapp")) return ("W", "#162A20", "#25D366");
        if (lower.Contains("discord")) return ("D", "#1B1E38", "#7289DA");
        if (lower.Contains("telegram")) return ("T", "#162533", "#2AABEE");
        if (lower.Contains("slack")) return ("S", "#2A1B29", "#E01E5A");
        if (lower.Contains("spotify")) return ("S", "#14291C", "#1DB954");
        if (lower.Contains("nvidia")) return ("N", "#1D2A14", "#76B900");
        if (lower.Contains("teams")) return ("T", "#1C1D36", "#7B83EB");
        if (lower.Contains("outlook") || lower.Contains("mail")) return ("M", "#162436", "#38BDF8");
        if (lower.Contains("github")) return ("G", "#1F2026", "#F4F4F5");
        if (lower.Contains("chrome")) return ("C", "#1E222B", "#60A5FA");
        if (lower.Contains("edge")) return ("E", "#15262E", "#22D3EE");
        if (lower.Contains("powershell") || lower.Contains("terminal")) return (">_", "#182130", "#60A5FA");
        if (lower.Contains("youtube")) return ("Y", "#2D1819", "#FF453A");

        var initial = name.FirstOrDefault(char.IsLetterOrDigit);
        var label = initial != '\0' ? char.ToUpperInvariant(initial).ToString() : "N";
        return (label, "#1E1E28", "#D4D4DC");
    }

    private static Brush CreateFrozenBrush(string hex, string fallbackHex)
    {
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
        catch
        {
            var color = (Color)ColorConverter.ConvertFromString(fallbackHex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }

    public void Dispose()
    {
        if (_service is not null)
        {
            _service.NotificationsUpdated -= OnNotificationsUpdated;
            _service.AccessStateChanged -= OnAccessStateChanged;
        }
    }
}
