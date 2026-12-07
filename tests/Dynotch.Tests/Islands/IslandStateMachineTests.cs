using Dynotch.Core.Islands;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Islands;

public class IslandStateMachineTests
{
    private static IslandActivity A(string id, IslandPriority p, TimeSpan? duration = null, IslandActivityKind kind = IslandActivityKind.SystemEvent) =>
        new() { Id = id, Kind = kind, Priority = p, Duration = duration };

    [Fact]
    public void Starts_idle()
    {
        using var sm = new IslandStateMachine(new FakeTimeProvider());
        Assert.Null(sm.Current);
        Assert.Equal(IslandActivityKind.Idle, sm.CurrentKind);
    }

    [Fact]
    public void Higher_priority_preempts_and_lower_resurfaces_when_dismissed()
    {
        using var sm = new IslandStateMachine(new FakeTimeProvider());
        sm.Post(A("song", IslandPriority.Normal, kind: IslandActivityKind.Media));
        sm.Post(A("rec", IslandPriority.Critical, kind: IslandActivityKind.Recording));
        Assert.Equal("rec", sm.Current!.Id);

        sm.Post(A("weather", IslandPriority.Low));
        Assert.Equal("rec", sm.Current!.Id);

        Assert.True(sm.Dismiss("rec"));
        Assert.Equal("song", sm.Current!.Id);
        Assert.Equal(["song", "weather"], sm.Active.Select(a => a.Id));
    }

    [Fact]
    public void Same_priority_most_recent_wins()
    {
        using var sm = new IslandStateMachine(new FakeTimeProvider());
        sm.Post(A("a", IslandPriority.Normal));
        sm.Post(A("b", IslandPriority.Normal));
        Assert.Equal("b", sm.Current!.Id);
    }

    [Fact]
    public void Activities_expire_after_their_duration()
    {
        var time = new FakeTimeProvider();
        using var sm = new IslandStateMachine(time);
        sm.Post(A("base", IslandPriority.Normal));
        sm.Post(A("toast", IslandPriority.High, TimeSpan.FromSeconds(3)));

        var reasons = new List<IslandStateChangeReason>();
        sm.StateChanged += (_, e) => reasons.Add(e.Reason);

        time.Advance(TimeSpan.FromSeconds(2.9));
        Assert.Equal("toast", sm.Current!.Id);

        time.Advance(TimeSpan.FromSeconds(0.2));
        Assert.Equal("base", sm.Current!.Id);
        Assert.Equal([IslandStateChangeReason.Expired], reasons);
    }

    [Fact]
    public void Reposting_resets_expiry_and_raises_update()
    {
        var time = new FakeTimeProvider();
        using var sm = new IslandStateMachine(time);
        sm.Post(A("t", IslandPriority.Normal, TimeSpan.FromSeconds(2)));

        IslandStateChangedEventArgs? last = null;
        sm.StateChanged += (_, e) => last = e;

        time.Advance(TimeSpan.FromSeconds(1.5));
        sm.Post(A("t", IslandPriority.Normal, TimeSpan.FromSeconds(2)) with { Title = "updated" });
        Assert.Equal(IslandStateChangeReason.Updated, last!.Reason);

        time.Advance(TimeSpan.FromSeconds(1.5)); // old timer would have fired here
        Assert.Equal("updated", sm.Current!.Title);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(sm.Current);
    }

    [Fact]
    public void Queuing_lower_priority_does_not_raise()
    {
        using var sm = new IslandStateMachine(new FakeTimeProvider());
        sm.Post(A("rec", IslandPriority.Critical));
        var raised = 0;
        sm.StateChanged += (_, _) => raised++;
        sm.Post(A("low", IslandPriority.Low));
        Assert.Equal(0, raised);
    }

    [Fact]
    public void Clear_returns_to_idle()
    {
        using var sm = new IslandStateMachine(new FakeTimeProvider());
        sm.Post(A("a", IslandPriority.Normal));
        sm.Post(A("b", IslandPriority.High));
        IslandStateChangedEventArgs? last = null;
        sm.StateChanged += (_, e) => last = e;
        sm.Clear();
        Assert.Null(sm.Current);
        Assert.Equal(IslandStateChangeReason.Cleared, last!.Reason);
        Assert.False(sm.Dismiss("a"));
    }

    [Fact]
    public void Rejects_invalid_activities()
    {
        using var sm = new IslandStateMachine(new FakeTimeProvider());
        Assert.Throws<ArgumentException>(() => sm.Post(A(" ", IslandPriority.Normal)));
        Assert.Throws<ArgumentOutOfRangeException>(() => sm.Post(A("x", IslandPriority.Normal, TimeSpan.Zero)));
    }

    [Fact]
    public void Updates_of_an_ongoing_activity_do_not_push_away_a_newer_equal_one()
    {
        var time = new FakeTimeProvider();
        using var sm = new IslandStateMachine(time);
        sm.Post(A("discord.voice", IslandPriority.High));
        sm.Post(A("notification", IslandPriority.High, TimeSpan.FromSeconds(6), IslandActivityKind.Notification) with { RequestsPeek = true });
        Assert.Equal("notification", sm.Current!.Id);

        // Someone starts and stops talking: the call refreshes several times.
        sm.Post(A("discord.voice", IslandPriority.High) with { Title = "speaking" });
        time.Advance(TimeSpan.FromSeconds(2));
        sm.Post(A("discord.voice", IslandPriority.High) with { Title = "quiet" });
        Assert.Equal("notification", sm.Current!.Id);

        // The notification ends on its own; the call comes back with its latest data.
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal("discord.voice", sm.Current!.Id);
        Assert.Equal("quiet", sm.Current!.Title);
    }

    [Fact]
    public void A_repost_that_asks_to_be_shown_goes_in_front_again()
    {
        using var sm = new IslandStateMachine(new FakeTimeProvider());
        sm.Post(A("song", IslandPriority.Normal, kind: IslandActivityKind.Media));
        sm.Post(A("download", IslandPriority.Normal));
        Assert.Equal("download", sm.Current!.Id);

        sm.Post(A("song", IslandPriority.Normal, kind: IslandActivityKind.Media) with { RequestsPeek = true }); // new track
        Assert.Equal("song", sm.Current!.Id);
    }

    [Fact]
    public void An_update_in_place_still_resets_the_expiry()
    {
        var time = new FakeTimeProvider();
        using var sm = new IslandStateMachine(time);
        sm.Post(A("vol", IslandPriority.High, TimeSpan.FromSeconds(2)));
        time.Advance(TimeSpan.FromSeconds(1.5));
        sm.Post(A("vol", IslandPriority.High, TimeSpan.FromSeconds(2)));
        time.Advance(TimeSpan.FromSeconds(1.5));
        Assert.Equal("vol", sm.Current!.Id); // the first timer no longer removes it
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(sm.Current);
    }
}
