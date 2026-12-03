using Dynotch.Core.Abstractions;
using Dynotch.Core.Islands;
using Dynotch.Core.Notifications;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Notifications;

internal static class N
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 29, 22, 0, 0, TimeSpan.Zero);

    public static IslandNotification Make(uint id, string app = "WhatsApp", string? title = "Mamá", string? body = "Hola", int minute = 0) =>
        new(id, app + "!App", app, title, body, T0.AddMinutes(minute), null);
}

public class NotificationCenterTests
{
    [Fact]
    public void Groups_by_app_and_title_newest_first()
    {
        var c = new NotificationCenter();
        c.Add(N.Make(1, minute: 1));
        c.Add(N.Make(2, minute: 2));
        c.Add(N.Make(3, title: "Trabajo", minute: 3));
        c.Add(N.Make(4, app: "Discord", title: "Ana", minute: 0));

        var groups = c.Groups;
        Assert.Equal(3, groups.Count);
        Assert.Equal("Trabajo", groups[0].Title);
        Assert.Equal(2, groups[1].Count);
        Assert.Equal(2u, groups[1].Latest.Id);
        Assert.Equal("Discord", groups[2].AppName);
    }

    [Fact]
    public void Remove_reports_remaining_group()
    {
        var c = new NotificationCenter();
        c.Add(N.Make(1));
        c.Add(N.Make(2));
        var r = c.Remove(1)!.Value;
        Assert.Equal(1, r.Remaining!.Count);
        Assert.Null(c.Remove(2)!.Value.Remaining);
        Assert.Null(c.Remove(99));
    }

    [Fact]
    public void Capacity_drops_oldest_and_same_id_replaces()
    {
        var c = new NotificationCenter(capacity: 2);
        c.Add(N.Make(1, minute: 1));
        c.Add(N.Make(2, minute: 2));
        c.Add(N.Make(3, minute: 3));
        Assert.Equal(2, c.Count);
        c.Add(N.Make(3, body: "edited", minute: 3));
        Assert.Equal(2, c.Count);
        Assert.Equal("edited", c.Groups[0].Latest.Body);
    }

    [Fact]
    public void RemoveApp_and_Clear_return_ids()
    {
        var c = new NotificationCenter();
        c.Add(N.Make(1));
        c.Add(N.Make(2, app: "Discord"));
        Assert.Equal([1u], c.RemoveApp("WhatsApp!App"));
        Assert.Equal([2u], c.Clear());
        Assert.Empty(c.Groups);
    }
}

public class NotificationDiffTests
{
    [Fact]
    public void Computes_added_and_removed()
    {
        var (added, removed) = NotificationDiff.Compute([1, 2, 3], [2, 3, 4, 5]);
        Assert.Equal([4u, 5u], added);
        Assert.Equal([1u], removed);
    }

    [Fact]
    public void Empty_sets()
    {
        var (added, removed) = NotificationDiff.Compute([], []);
        Assert.Empty(added);
        Assert.Empty(removed);
    }
}

public class NotificationModuleTests
{
    private sealed class FakeProvider : INotificationProvider
    {
        public event EventHandler<NotificationAddedEventArgs>? Added;
        public event EventHandler<uint>? Removed;
        public NotificationAccess Access = NotificationAccess.Allowed;
        public List<uint> RemovedFromSystem { get; } = [];
        public int Starts, Stops;
        public bool IsRealTime => false;

        public Task<NotificationAccess> StartAsync(CancellationToken c = default)
        {
            Starts++;
            return Task.FromResult(Access);
        }

        public Task StopAsync(CancellationToken c = default)
        {
            Stops++;
            return Task.CompletedTask;
        }

        public Task<bool> RemoveAsync(uint id, CancellationToken c = default)
        {
            RemovedFromSystem.Add(id);
            return Task.FromResult(true);
        }

        public void Add(IslandNotification n, bool initial = false) => Added?.Invoke(this, new NotificationAddedEventArgs(n, initial));
        public void Remove(uint id) => Removed?.Invoke(this, id);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NullStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Rig
    {
        public FakeTimeProvider Time { get; } = new(N.T0);
        public FakeProvider Provider { get; } = new();
        public IslandStateMachine States { get; }
        public SettingsService Settings { get; }
        public NotificationModule Module { get; }

        public Rig()
        {
            States = new IslandStateMachine(Time);
            Settings = new SettingsService(new NullStore(), Time);
            Module = new NotificationModule(Provider, States, Settings);
        }
    }

    [Fact]
    public async Task Initial_notifications_fill_the_center_silently()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Add(N.Make(1), initial: true);
        Assert.Equal(1, r.Module.Center.Count);
        Assert.Null(r.States.Current);
    }

    [Fact]
    public async Task New_notification_posts_high_priority_peek_that_expires()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Add(N.Make(1));

        var a = r.States.Current!;
        Assert.Equal(IslandActivityKind.Notification, a.Kind);
        Assert.Equal(IslandPriority.High, a.Priority);
        Assert.True(a.RequestsPeek);
        Assert.Equal("WhatsApp · Mamá", a.Title);
        Assert.Equal("Hola", a.Subtitle);

        r.Time.Advance(NotificationModule.DisplayDuration + TimeSpan.FromMilliseconds(1));
        Assert.Null(r.States.Current);
        Assert.Equal(1, r.Module.Center.Count); // still listed in the panel
    }

    [Fact]
    public async Task Same_conversation_is_grouped_with_count()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Add(N.Make(1, body: "uno"));
        r.Provider.Add(N.Make(2, body: "dos"));
        r.Provider.Add(N.Make(3, body: "tres"));
        Assert.Single(r.States.Active);
        Assert.Contains("3", r.States.Current!.Subtitle);
        Assert.EndsWith("tres", r.States.Current!.Subtitle);
    }

    [Fact]
    public async Task Notifications_preempt_media_but_not_recording()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.States.Post(new IslandActivity { Id = "media", Kind = IslandActivityKind.Media, Priority = IslandPriority.Normal });
        r.Provider.Add(N.Make(1));
        Assert.Equal(IslandActivityKind.Notification, r.States.CurrentKind);

        r.States.Post(new IslandActivity { Id = "rec", Kind = IslandActivityKind.Recording, Priority = IslandPriority.Critical });
        r.Provider.Add(N.Make(2, title: "Otro"));
        Assert.Equal(IslandActivityKind.Recording, r.States.CurrentKind);
    }

    [Fact]
    public async Task Muted_apps_are_ignored_and_removed()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Add(N.Make(1));
        r.Module.Mute("WhatsApp!App");
        Assert.Equal(0, r.Module.Center.Count);
        Assert.Null(r.States.Current);

        r.Provider.Add(N.Make(2));
        Assert.Equal(0, r.Module.Center.Count);

        r.Module.Unmute("WhatsApp!App");
        r.Provider.Add(N.Make(3));
        Assert.Equal(1, r.Module.Center.Count);
    }

    [Fact]
    public async Task System_removal_updates_or_dismisses()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Add(N.Make(1));
        r.Provider.Add(N.Make(2));
        r.Provider.Remove(2);
        Assert.Equal(1, ((NotificationGroup)r.States.Current!.Payload!).Count);
        r.Provider.Remove(1);
        Assert.Null(r.States.Current);
    }

    [Fact]
    public async Task Dismiss_removes_from_island_and_system()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Add(N.Make(1));
        r.Provider.Add(N.Make(2));
        await r.Module.DismissAsync(r.Module.Center.Groups[0].Key);
        Assert.Null(r.States.Current);
        Assert.Equal([1u, 2u], r.Provider.RemovedFromSystem);
    }

    [Fact]
    public async Task Hidden_preview_shows_no_message_text()
    {
        var r = new Rig();
        r.Settings.Update(s => s with { Notifications = s.Notifications with { ShowPreview = false } });
        await r.Module.StartAsync(default);
        r.Provider.Add(N.Make(1, body: "secreto"));
        Assert.DoesNotContain("secreto", r.States.Current!.Subtitle ?? string.Empty);
    }

    [Fact]
    public async Task Open_requests_the_sender_app()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        string? opened = null;
        r.Module.OpenRequested += (_, app) => opened = app;
        r.Provider.Add(N.Make(1));
        r.Module.Open(r.Module.Center.Groups[0].Key);
        Assert.Equal("WhatsApp!App", opened);
        Assert.Null(r.States.Current);
    }

    [Fact]
    public async Task Disabling_stops_listening_and_clears()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Add(N.Make(1));
        r.Settings.Update(s => s with { Notifications = s.Notifications with { Enabled = false } });
        await Task.Delay(50);
        Assert.Equal(1, r.Provider.Stops);
        Assert.Equal(0, r.Module.Center.Count);
        Assert.Null(r.States.Current);
    }

    [Fact]
    public async Task Denied_access_does_not_listen()
    {
        var r = new Rig();
        r.Provider.Access = NotificationAccess.Denied;
        await r.Module.StartAsync(default);
        Assert.False(r.Module.IsRunning);
        r.Provider.Add(N.Make(1));
        Assert.Equal(0, r.Module.Center.Count);
    }

    [Fact]
    public void Settings_with_equal_muted_lists_are_equal()
    {
        var a = new NotificationSettings { MutedApps = ["A", "B"] };
        var b = new NotificationSettings { MutedApps = new List<string> { "a", "b" } };
        Assert.Equal(a, b);
        Assert.Equal(new AppSettings(), SettingsNormalizer.Normalize(new AppSettings()));
    }
}
