using Dynotch.Core.Abstractions;
using Dynotch.Core.Islands;
using Dynotch.Core.Media;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Media;

public class MediaSnapshotTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 22, 0, 0, TimeSpan.Zero);

    internal static MediaSnapshot Snap(string title = "Song", MediaPlaybackStatus status = MediaPlaybackStatus.Playing,
        double pos = 10, double dur = 200, DateTimeOffset? at = null, double rate = 1, MediaCapabilities caps = (MediaCapabilities)63,
        byte[]? art = null) =>
        new("Spotify.exe", title, "Artist", "Album", status, TimeSpan.FromSeconds(pos), TimeSpan.FromSeconds(dur),
            at ?? T0, rate, false, MediaRepeatMode.None, caps, art);

    [Fact]
    public void Extrapolates_while_playing_only()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), Snap().EstimatePosition(T0.AddSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(10), Snap(status: MediaPlaybackStatus.Paused).EstimatePosition(T0.AddSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(20), Snap(rate: 2).EstimatePosition(T0.AddSeconds(5)));
    }

    [Fact]
    public void Clamps_to_duration_and_handles_unknown_timeline()
    {
        Assert.Equal(TimeSpan.FromSeconds(200), Snap(pos: 195).EstimatePosition(T0.AddMinutes(5)));
        Assert.Equal(1, Snap(pos: 195).Progress(T0.AddMinutes(5)));
        Assert.Equal(0, Snap(dur: 0).Progress(T0));
        Assert.Equal(0.5, Snap(pos: 100).Progress(T0), 3);
    }

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Media Player")]
    [InlineData("msedge.exe", "Microsoft Edge")]
    [InlineData(@"C:\Program Files\VideoLAN\VLC\vlc.exe", "VLC")]
    [InlineData("someplayer", "Someplayer")]
    [InlineData("", "")]
    public void Friendly_app_names(string id, string expected) => Assert.Equal(expected, MediaAppNames.Friendly(id));
}

public class MediaModuleTests
{
    private sealed class FakeProvider : IMediaProvider
    {
        public MediaSnapshot? Current { get; set; }
        public event EventHandler<MediaSnapshot?>? Changed;
        public List<string> Calls { get; } = [];

        public void Push(MediaSnapshot? s)
        {
            Current = s;
            Changed?.Invoke(this, s);
        }

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<bool> PlayPauseAsync(CancellationToken c = default) => Call("playpause");
        public Task<bool> NextAsync(CancellationToken c = default) => Call("next");
        public Task<bool> PreviousAsync(CancellationToken c = default) => Call("prev");
        public Task<bool> SeekAsync(TimeSpan p, CancellationToken c = default) => Call($"seek:{p.TotalSeconds}");
        public Task<bool> SetShuffleAsync(bool e, CancellationToken c = default) => Call($"shuffle:{e}");
        public Task<bool> SetRepeatAsync(MediaRepeatMode m, CancellationToken c = default) => Call($"repeat:{m}");
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private Task<bool> Call(string name)
        {
            Calls.Add(name);
            return Task.FromResult(true);
        }
    }

    private sealed class NullStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Rig
    {
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 11, 29, 22, 0, 0, TimeSpan.Zero));
        public FakeProvider Provider { get; } = new();
        public IslandStateMachine States { get; }
        public SettingsService Settings { get; }
        public MediaModule Module { get; }
        public List<IslandStateChangedEventArgs> Changes { get; } = [];

        public Rig()
        {
            States = new IslandStateMachine(Time);
            Settings = new SettingsService(new NullStore(), Time);
            Module = new MediaModule(Provider, States, Settings, Time);
            States.StateChanged += (_, e) => Changes.Add(e);
        }

        public MediaSnapshot Snap(string title = "Song", MediaPlaybackStatus status = MediaPlaybackStatus.Playing, double pos = 10) =>
            MediaSnapshotTests.Snap(title, status, pos, at: Time.GetUtcNow());
    }

    [Fact]
    public async Task New_track_posts_media_activity_with_peek()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Push(r.Snap());

        var current = r.States.Current!;
        Assert.Equal(IslandActivityKind.Media, current.Kind);
        Assert.Equal("Song", current.Title);
        Assert.Equal("Artist", current.Subtitle);
        Assert.True(current.RequestsPeek);
        Assert.True(ActivityPeek.ShouldPeek(r.Changes[^1]));
    }

    [Fact]
    public async Task Timeline_ticks_are_ignored_but_seeks_and_status_changes_repost_without_peek()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Push(r.Snap(pos: 10));
        var before = r.Changes.Count;

        r.Time.Advance(TimeSpan.FromSeconds(5));
        r.Provider.Push(r.Snap(pos: 15.3)); // consistent with extrapolation
        Assert.Equal(before, r.Changes.Count);

        r.Provider.Push(r.Snap(pos: 90)); // seek
        Assert.Equal(before + 1, r.Changes.Count);
        Assert.False(r.States.Current!.RequestsPeek);
        Assert.False(ActivityPeek.ShouldPeek(r.Changes[^1]));

        r.Provider.Push(r.Snap(status: MediaPlaybackStatus.Paused, pos: 90));
        Assert.Equal(before + 2, r.Changes.Count);
    }

    [Fact]
    public async Task Track_change_peeks_again()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Push(r.Snap("A"));
        r.Provider.Push(r.Snap("B"));
        Assert.Equal(IslandStateChangeReason.Updated, r.Changes[^1].Reason);
        Assert.True(ActivityPeek.ShouldPeek(r.Changes[^1]));
    }

    [Fact]
    public async Task Paused_new_track_does_not_peek()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Push(r.Snap(status: MediaPlaybackStatus.Paused));
        Assert.False(r.States.Current!.RequestsPeek);
    }

    [Fact]
    public async Task Closed_or_empty_session_dismisses()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Push(r.Snap());
        r.Provider.Push(r.Snap(status: MediaPlaybackStatus.Closed));
        Assert.Null(r.States.Current);

        r.Provider.Push(r.Snap());
        r.Provider.Push(null);
        Assert.Null(r.States.Current);
    }

    [Fact]
    public async Task Disabling_in_settings_dismisses_and_reenabling_restores()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Push(r.Snap());
        r.Settings.Update(s => s with { Media = s.Media with { Enabled = false } });
        Assert.Null(r.States.Current);
        r.Settings.Update(s => s with { Media = s.Media with { Enabled = true } });
        Assert.Equal(IslandActivityKind.Media, r.States.CurrentKind);
    }

    [Fact]
    public async Task Hide_album_art_strips_thumbnail()
    {
        var r = new Rig();
        r.Settings.Update(s => s with { Media = s.Media with { ShowAlbumArt = false } });
        await r.Module.StartAsync(default);
        r.Provider.Push(r.Snap() with { Thumbnail = [1, 2, 3] });
        Assert.Null(((MediaSnapshot)r.States.Current!.Payload!).Thumbnail);
    }

    [Fact]
    public async Task Higher_priority_activity_preempts_media()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Push(r.Snap());
        r.States.Post(new IslandActivity { Id = "rec", Kind = IslandActivityKind.Recording, Priority = IslandPriority.Critical });
        Assert.Equal("rec", r.States.Current!.Id);
        r.States.Dismiss("rec");
        Assert.Equal(MediaModule.ActivityId, r.States.Current!.Id);
    }

    [Fact]
    public async Task Commands_reach_provider_and_skip_uses_estimated_position()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Push(r.Snap(pos: 10));
        r.Time.Advance(TimeSpan.FromSeconds(5));

        await r.Module.SkipAsync(MediaModule.SkipInterval);
        await r.Module.SkipAsync(TimeSpan.FromSeconds(-60));
        await r.Module.ToggleShuffleAsync();
        await r.Module.CycleRepeatAsync();
        await r.Module.PlayPauseAsync();

        Assert.Equal(["seek:25", "seek:0", "shuffle:True", "repeat:List", "playpause"], r.Provider.Calls);
    }

    [Fact]
    public async Task Skip_is_refused_without_seek_capability()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Provider.Push(r.Snap() with { Capabilities = MediaCapabilities.PlayPause });
        Assert.False(await r.Module.SkipAsync(MediaModule.SkipInterval));
        Assert.Empty(r.Provider.Calls);
    }

    [Theory]
    [InlineData(MediaRepeatMode.None, MediaRepeatMode.List)]
    [InlineData(MediaRepeatMode.List, MediaRepeatMode.Track)]
    [InlineData(MediaRepeatMode.Track, MediaRepeatMode.None)]
    public void Repeat_cycle(MediaRepeatMode from, MediaRepeatMode to) => Assert.Equal(to, MediaModule.NextRepeat(from));
}

public class MediaArtTrackerTests
{
    private static readonly byte[] VideoArt = [1, 2, 3];
    private static readonly byte[] AlbumArt = [9, 9, 9];

    [Fact]
    public void Keeps_same_instance_for_unchanged_art()
    {
        var t = new MediaArtTracker();
        var first = t.Resolve("song1", "A", VideoArt);
        var again = t.Resolve("song1", "A", [1, 2, 3]);
        Assert.Same(first, again);
    }

    [Fact]
    public void Drops_previous_items_art_when_new_item_has_none()
    {
        var t = new MediaArtTracker();
        Assert.NotNull(t.Resolve("video", null, VideoArt));
        // The player still exposes the video thumbnail for the new song (no album info).
        Assert.Null(t.Resolve("song", null, [1, 2, 3]));
        // Repeated metadata events keep rejecting it.
        Assert.Null(t.Resolve("song", null, [1, 2, 3]));
    }

    [Fact]
    public void No_art_means_no_art()
    {
        var t = new MediaArtTracker();
        t.Resolve("video", null, VideoArt);
        Assert.Null(t.Resolve("song", null, null));
    }

    [Fact]
    public void Same_album_tracks_may_share_art()
    {
        var t = new MediaArtTracker();
        t.Resolve("track1", "Album", AlbumArt);
        Assert.NotNull(t.Resolve("track2", "Album", [9, 9, 9]));
    }

    [Fact]
    public void Real_new_art_is_accepted_after_a_rejection()
    {
        var t = new MediaArtTracker();
        t.Resolve("video", null, VideoArt);
        Assert.Null(t.Resolve("song", null, [1, 2, 3]));
        Assert.Same(AlbumArt, t.Resolve("song", null, AlbumArt));
    }
}
