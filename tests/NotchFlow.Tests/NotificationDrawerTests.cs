using NotchFlow.App.ViewModels;
using NotchFlow.Core.Models;
using NotchFlow.Services.Notifications;

namespace NotchFlow.Tests;

public class NotificationDrawerTests
{
    [Fact]
    public void SplitToastTextElements_HandlesEmptySingleAndMultipleLines()
    {
        Assert.Equal((string.Empty, string.Empty), SystemNotificationService.SplitToastTextElements([]));
        Assert.Equal((string.Empty, string.Empty), SystemNotificationService.SplitToastTextElements(["  ", ""]));
        Assert.Equal(("You may have new messages", string.Empty),
            SystemNotificationService.SplitToastTextElements(["You may have new messages"]));
        Assert.Equal(("New Reward Available", "World of Tanks · Claim now"),
            SystemNotificationService.SplitToastTextElements(["New Reward Available", "World of Tanks", " ", "Claim now"]));
    }

    [Fact]
    public void DeriveAppNameFromId_FormatsCommonAppUserModelIds()
    {
        Assert.Equal("powershell",
            SystemNotificationService.DeriveAppNameFromId(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe"));
        Assert.Equal("nvapp", SystemNotificationService.DeriveAppNameFromId("com.nvidia.nvapp"));
        Assert.Equal("WhatsAppDesktop", SystemNotificationService.DeriveAppNameFromId("5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App"));
        Assert.Equal("System", SystemNotificationService.DeriveAppNameFromId(""));
    }

    [Fact]
    public void FormatSummary_FormatsZeroSingularPluralAndReadCounts()
    {
        Assert.Equal("0 notices", NotificationViewModel.FormatSummary(0, 0));
        Assert.Equal("1 notice · 1 new", NotificationViewModel.FormatSummary(1, 1));
        Assert.Equal("5 notices · 5 new", NotificationViewModel.FormatSummary(5, 5));
        Assert.Equal("5 notices · 2 new", NotificationViewModel.FormatSummary(5, 2));
        Assert.Equal("3 notices · 0 new", NotificationViewModel.FormatSummary(3, 0));
    }

    [Fact]
    public void ResolveAppBadge_ReturnsBrandedColorsAndFallbackInitial()
    {
        var wa = NotificationViewModel.ResolveAppBadge("WhatsApp");
        Assert.Equal("W", wa.Label);
        Assert.Equal("#25D366", wa.FgHex);

        var nv = NotificationViewModel.ResolveAppBadge("NVIDIA App");
        Assert.Equal("N", nv.Label);
        Assert.Equal("#76B900", nv.FgHex);

        var custom = NotificationViewModel.ResolveAppBadge("foobar app");
        Assert.Equal("F", custom.Label);
    }

    [Fact]
    public void NotificationViewModel_GroupsByAppOrdersNewestFirstAndTracksReadAndClearAll()
    {
        uint? dismissedId = null;
        int clearCalls = 0;

        using var vm = new NotificationViewModel(
            service: null,
            dismissAction: id => { dismissedId = id; return Task.CompletedTask; },
            clearAllAction: () => { clearCalls++; return Task.CompletedTask; },
            dispatcher: null);

        var baseTime = new DateTimeOffset(2026, 12, 23, 0, 38, 0, TimeSpan.Zero);
        var items = new[]
        {
            new SystemNotificationItem { Id = 1, AppName = "NVIDIA App", Title = "Driver update", Body = "566.14", Timestamp = baseTime.AddMinutes(-10) },
            new SystemNotificationItem { Id = 2, AppName = "WhatsApp", Title = "Older ping", Timestamp = baseTime.AddMinutes(-5) },
            new SystemNotificationItem { Id = 3, AppName = "WhatsApp", Title = "You may have new messages", Timestamp = baseTime },
            new SystemNotificationItem { Id = 4, AppName = "whatsapp", Title = "Second ping", Timestamp = baseTime.AddMinutes(-2) }
        };

        vm.ApplySnapshot(items);

        Assert.Equal(4, vm.TotalCount);
        Assert.Equal(4, vm.UnreadCount);
        Assert.True(vm.HasNotifications);
        Assert.True(vm.HasUnread);
        Assert.Equal("4 notices · 4 new", vm.SummaryText);
        Assert.Equal(2, vm.Groups.Count);

        var waGroup = vm.Groups[0];
        Assert.Equal("WhatsApp", waGroup.AppName);
        Assert.Equal("You may have new messages", waGroup.LatestTitle);
        Assert.Equal(3, waGroup.TotalCount);
        Assert.Equal(2, waGroup.AdditionalCount);
        Assert.Equal("+2", waGroup.AdditionalText);
        Assert.True(waGroup.HasUnread);

        // Toggle WhatsApp group -> expands and marks all 3 WhatsApp notices read
        vm.ToggleGroup(waGroup);
        Assert.True(waGroup.IsExpanded);
        Assert.False(waGroup.HasUnread);
        Assert.Equal("4 notices · 1 new", vm.SummaryText);

        // Refreshing snapshot preserves read state and expanded state, while a brand-new ID arrives unread
        var withNew = items.Append(new SystemNotificationItem
        {
            Id = 5, AppName = "WhatsApp", Title = "New message", Timestamp = baseTime.AddMinutes(1)
        }).ToArray();

        vm.ApplySnapshot(withNew);
        Assert.Equal(5, vm.TotalCount);
        Assert.Equal(2, vm.UnreadCount); // ID 1 (NVIDIA) + ID 5 (new WhatsApp)
        Assert.True(vm.Groups[0].IsExpanded);
        Assert.True(vm.Groups[0].HasUnread);
        Assert.Equal("5 notices · 2 new", vm.SummaryText);

        // Dismiss single entry calls backend and removes only that entry
        var entryToDismiss = vm.Groups[0].Items.First(e => e.Id == 5);
        vm.DismissNotificationCommand.Execute(entryToDismiss);
        Assert.Equal((uint)5, dismissedId);
        Assert.Equal(4, vm.TotalCount);
        Assert.Equal(1, vm.UnreadCount);

        // Clear all resets groups, totals, and calls backend
        vm.ClearAllCommand.Execute(null);
        Assert.Equal(1, clearCalls);
        Assert.Empty(vm.Groups);
        Assert.Equal(0, vm.TotalCount);
        Assert.Equal(0, vm.UnreadCount);
        Assert.False(vm.HasNotifications);
        Assert.False(vm.HasUnread);
        Assert.Equal("0 notices", vm.SummaryText);
    }

    [Fact]
    public void NotificationViewModel_DismissGroup_RemovesOnlyTargetGroupAndUpdatesTooltip()
    {
        List<uint> dismissedBatch = [];

        using var vm = new NotificationViewModel(
            service: null,
            dismissManyAction: ids => { dismissedBatch = ids.ToList(); return Task.CompletedTask; },
            clearAllAction: () => Task.CompletedTask,
            dispatcher: null);

        var t = new DateTimeOffset(2026, 12, 23, 12, 30, 0, TimeSpan.Zero);
        vm.ApplySnapshot([
            new SystemNotificationItem { Id = 10, AppName = "NVIDIA App", Title = "Driver", Timestamp = t.AddMinutes(-5) },
            new SystemNotificationItem { Id = 11, AppName = "WhatsApp", Title = "Msg 1", Timestamp = t.AddMinutes(-1) },
            new SystemNotificationItem { Id = 12, AppName = "WhatsApp", Title = "Msg 2", Timestamp = t }
        ]);

        var wa = vm.Groups[0];
        var nv = vm.Groups[1];
        Assert.Equal("Clear WhatsApp notifications", wa.DismissButtonTooltip);
        Assert.Equal("Clear notification", nv.DismissButtonTooltip);

        vm.DismissGroupCommand.Execute(nv);
        Assert.Equal([(uint)10], dismissedBatch);
        Assert.Single(vm.Groups);
        Assert.Equal("WhatsApp", vm.Groups[0].AppName);
        Assert.Equal(2, vm.TotalCount);

        vm.DismissGroupCommand.Execute(vm.Groups[0]);
        Assert.Equal([(uint)12, (uint)11], dismissedBatch);
        Assert.Empty(vm.Groups);
        Assert.Equal("0 notices", vm.SummaryText);
    }
}
