using Dynotch.App.Platform.Notifications;
using Dynotch.Core.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Dynotch.IntegrationTests;

/// <summary>
/// Spec §55 "notifications": the real UserNotificationListener provider. Read-only: it never asks for access (that
/// prompt belongs to the user), never removes a notification and never prints notification content.
/// </summary>
public class NotificationIntegrationTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task Initial_sync_matches_the_system_list()
    {
        var listener = UserNotificationListener.Current;
        var status = listener.GetAccessStatus();
        if (status != UserNotificationListenerAccessStatus.Allowed)
        {
            output.WriteLine($"Notification access: {status}; only the refusal path was checked.");
            if (status == UserNotificationListenerAccessStatus.Unspecified)
            {
                return; // starting would show the access prompt, which only the user should answer
            }

            // Without access the provider must report it instead of failing; no dispatcher is needed for that.
            await using var denied = new WindowsNotificationProvider(NullLogger<WindowsNotificationProvider>.Instance, null!);
            Assert.Equal(NotificationAccess.Denied, await denied.StartAsync());
            return;
        }

        var system = await listener.GetNotificationsAsync(NotificationKinds.Toast);
        var added = new List<NotificationAddedEventArgs>();
        await using var provider = new WindowsNotificationProvider(NullLogger<WindowsNotificationProvider>.Instance, null!);
        provider.Added += (_, e) =>
        {
            lock (added)
            {
                added.Add(e);
            }
        };

        Assert.Equal(NotificationAccess.Allowed, await provider.StartAsync());
        await provider.StopAsync();

        output.WriteLine($"Access allowed; {added.Count} existing notifications, real time: {provider.IsRealTime}.");
        lock (added)
        {
            // Existing notifications arrive flagged as initial (no peek), each once, each with an id Windows knows.
            Assert.All(added, e => Assert.True(e.IsInitial));
            Assert.Equal(added.Count, added.Select(e => e.Notification.Id).Distinct().Count());
            var ids = system.Select(n => n.Id).ToHashSet();
            var known = added.Count(e => ids.Contains(e.Notification.Id));
            // Notifications can come and go between the two reads, but almost all must match.
            Assert.True(known >= Math.Min(added.Count, ids.Count) - 2, $"{known} of {added.Count} / {ids.Count}");
            Assert.All(added, e => Assert.False(string.IsNullOrEmpty(e.Notification.AppName) && string.IsNullOrEmpty(e.Notification.AppId)));
        }
    }
}
