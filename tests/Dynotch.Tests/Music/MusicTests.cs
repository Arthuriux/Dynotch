using Dynotch.Core.Islands;
using Dynotch.Core.Media;
using Dynotch.Core.Music;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Music;

public class AudDResponseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    // Shape from docs.audd.io (trimmed).
    private const string Success = """
        {"status":"success","result":{"artist":"Imagine Dragons","title":"Warriors","album":"Warriors","release_date":"2014-09-18",
         "label":"Universal Music","timecode":"02:32","song_link":"https://lis.tn/Warriors",
         "apple_music":{"url":"https://music.apple.com/us/album/warriors/1440831203?i=1440831624",
           "artwork":{"width":1500,"height":1500,"url":"https://is1-ssl.mzstatic.com/image/thumb/x/{w}x{h}bb.jpeg"}},
         "spotify":{"external_urls":{"spotify":"https://open.spotify.com/track/1lgN0A2Vki2FTON5PYq42m"},
           "album":{"images":[{"height":640,"url":"https://i.scdn.co/image/640","width":640},
                              {"height":300,"url":"https://i.scdn.co/image/300","width":300},
                              {"height":64,"url":"https://i.scdn.co/image/64","width":64}]}}}}
        """;

    [Fact]
    public void Parses_a_match_with_links_and_cover()
    {
        var r = AudDResponse.Parse(Success, Now);
        Assert.Equal(RecognitionStatus.Found, r.Status);
        var s = r.Song!;
        Assert.Equal("Warriors", s.Title);
        Assert.Equal("Imagine Dragons", s.Artist);
        Assert.Equal("Warriors", s.Album);
        Assert.Equal("AudD", s.Service);
        Assert.Equal("https://i.scdn.co/image/300", s.ArtworkUrl);
        Assert.Equal("https://open.spotify.com/track/1lgN0A2Vki2FTON5PYq42m", s.Links[SongLinks.Spotify]);
        Assert.StartsWith("https://music.apple.com/", s.Links[SongLinks.AppleMusic]);
        Assert.Equal("https://lis.tn/Warriors", s.Links[SongLinks.SongPage]);
        Assert.Equal(Now, s.RecognizedAt);
        Assert.Equal("Warriors — Imagine Dragons", s.Summary);
    }

    [Fact]
    public void Apple_artwork_template_is_used_without_spotify()
    {
        const string json = """
            {"status":"success","result":{"artist":"A","title":"T","album":"Al",
             "apple_music":{"url":"https://music.apple.com/x","artwork":{"url":"https://cdn.example/{w}x{h}bb.jpeg"}}}}
            """;
        Assert.Equal("https://cdn.example/300x300bb.jpeg", AudDResponse.Parse(json, Now).Song!.ArtworkUrl);
    }

    [Theory]
    [InlineData("""{"status":"success","result":null}""")]
    [InlineData("""{"status":"success","result":[]}""")]
    [InlineData("""{"status":"success","result":{"artist":"x","title":""}}""")]
    public void No_match(string json) => Assert.Equal(RecognitionStatus.NotFound, AudDResponse.Parse(json, Now).Status);

    [Fact]
    public void Errors_and_garbage_never_throw()
    {
        var e = AudDResponse.Parse("""{"status":"error","error":{"error_code":900,"error_message":"Wrong API token"}}""", Now);
        Assert.Equal(RecognitionStatus.Failed, e.Status);
        Assert.Contains("900", e.Error);
        Assert.Equal(RecognitionStatus.Failed, AudDResponse.Parse("<html>", Now).Status);
        Assert.Equal(RecognitionStatus.Failed, AudDResponse.Parse("[]", Now).Status);
    }

    [Fact]
    public void Non_https_links_are_dropped()
    {
        const string json = """
            {"status":"success","result":{"artist":"A","title":"T","song_link":"javascript:alert(1)",
             "spotify":{"external_urls":{"spotify":"http://insecure.example"}}}}
            """;
        Assert.Empty(AudDResponse.Parse(json, Now).Song!.Links);
    }
}

public class SongLinksTests
{
    private static RecognizedSong Song(Dictionary<string, string>? links = null) => new()
    {
        Id = "1", Title = "Bohemian Rhapsody", Artist = "Queen", Service = "AudD", Links = links ?? [],
    };

    [Fact]
    public void Direct_links_win_and_others_are_searches()
    {
        var s = Song(new() { [SongLinks.Spotify] = "https://open.spotify.com/track/abc" });
        Assert.Equal("https://open.spotify.com/track/abc", SongLinks.For(s, SongLinks.Spotify));
        Assert.Equal("https://www.youtube.com/results?search_query=Bohemian%20Rhapsody%20Queen", SongLinks.For(s, SongLinks.YouTube));
        Assert.Equal("https://music.apple.com/search?term=Bohemian%20Rhapsody%20Queen", SongLinks.For(s, SongLinks.AppleMusic));
        Assert.Equal("https://open.spotify.com/search/Bohemian%20Rhapsody%20Queen", SongLinks.For(Song(), SongLinks.Spotify));
    }
}

public class AudioClipTests
{
    [Fact]
    public void Wav_header_is_valid_pcm_mono()
    {
        var clip = new AudioClip([0, 1000, -1000, 32767], 16000);
        var wav = clip.ToWav();
        Assert.Equal(44 + 8, wav.Length);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(1, BitConverter.ToInt16(wav, 20));     // PCM
        Assert.Equal(1, BitConverter.ToInt16(wav, 22));     // mono
        Assert.Equal(16000, BitConverter.ToInt32(wav, 24));
        Assert.Equal(8, BitConverter.ToInt32(wav, 40));     // data size
        Assert.Equal(1000, BitConverter.ToInt16(wav, 46));
        Assert.Equal(TimeSpan.FromSeconds(4 / 16000.0), clip.Duration);
    }

    [Fact]
    public void Silence_detection()
    {
        Assert.True(new AudioClip([], 16000).IsSilent);
        Assert.True(new AudioClip([5, -20, 60], 16000).IsSilent);
        Assert.False(new AudioClip([5, -20, 6000], 16000).IsSilent);
    }
}

public class SongRecognitionModuleTests
{
    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class FakeSampler : ILoopbackSampler
    {
        public bool Silent { get; set; }
        public int Calls { get; private set; }

        public Task<AudioClip> CaptureAsync(TimeSpan duration, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new AudioClip(Silent ? new short[100] : [0, 5000, -5000], 16000));
        }
    }

    private sealed class FakeProvider : IMusicRecognitionProvider
    {
        public bool Configured { get; set; } = true;
        public RecognitionOutcome Outcome { get; set; } = RecognitionOutcome.NotFound;
        public int Calls { get; private set; }
        public string Id => "audd";
        public string ServiceName => "AudD";
        public bool RequiresInternet => true;
        public bool IsConfigured => Configured;

        public Task<RecognitionOutcome> IdentifyAsync(AudioClip clip, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Outcome);
        }
    }

    private sealed class MemoryStore : ISongHistoryStore
    {
        public List<RecognizedSong> Rows { get; } = [];
        public Task<IReadOnlyList<RecognizedSong>> LoadAsync(CancellationToken c = default) => Task.FromResult<IReadOnlyList<RecognizedSong>>(Rows.ToList());
        public Task AddAsync(RecognizedSong song, CancellationToken c = default) { Rows.Add(song); return Task.CompletedTask; }
        public Task DeleteAsync(string id, CancellationToken c = default) { Rows.RemoveAll(r => r.Id == id); return Task.CompletedTask; }
        public Task ClearAsync(CancellationToken c = default) { Rows.Clear(); return Task.CompletedTask; }
    }

    private sealed class Rig
    {
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        public FakeSampler Sampler { get; } = new();
        public FakeProvider Provider { get; } = new();
        public MemoryStore Store { get; } = new();
        public IslandStateMachine States { get; }
        public SettingsService Settings { get; }
        public MediaSnapshot? Media { get; set; }
        public SongRecognitionModule Module { get; }

        public Rig(bool online)
        {
            States = new IslandStateMachine(Time);
            Settings = new SettingsService(new NullSettingsStore(), Time);
            if (online)
            {
                Settings.Update(s => s with { Music = s.Music with { OnlineProvider = "audd" } });
            }

            Module = new SongRecognitionModule([Provider], Sampler, Store, () => Media, States, Settings, Time);
        }
    }

    private static RecognizedSong Song(string id = "1") => new() { Id = id, Title = "Warriors", Artist = "Imagine Dragons", Service = "AudD" };

    private static MediaSnapshot Playing(string? title) => new("Spotify.exe", title, "Queen", "A Night at the Opera",
        MediaPlaybackStatus.Playing, TimeSpan.Zero, TimeSpan.FromMinutes(6), DateTimeOffset.UnixEpoch, 1, null, null, MediaCapabilities.None, null);

    [Fact]
    public async Task Online_provider_identifies_and_remembers()
    {
        var r = new Rig(online: true);
        r.Provider.Outcome = new RecognitionOutcome(RecognitionStatus.Found, Song());
        RecognizedSong? raised = null;
        r.Module.Recognized += (_, s) => raised = s;

        var song = await r.Module.IdentifyAsync();
        Assert.Equal("Warriors", song!.Title);
        Assert.Same(song, raised);
        Assert.Equal(1, r.Sampler.Calls);
        Assert.Single(r.Module.History);
        Assert.Single(r.Store.Rows);
        var activity = r.States.Current!;
        Assert.Equal("Warriors", activity.Title);
        Assert.IsType<SongPayload>(activity.Payload);
        Assert.True(activity.RequestsPeek);
    }

    [Fact]
    public async Task Silence_is_never_sent_to_the_service()
    {
        var r = new Rig(online: true);
        r.Sampler.Silent = true;
        Assert.Null(await r.Module.IdentifyAsync());
        Assert.Equal(0, r.Provider.Calls);
        Assert.Empty(r.Module.History);
    }

    [Fact]
    public async Task Without_online_provider_media_apps_are_used_offline()
    {
        var r = new Rig(online: false);
        r.Media = Playing("Bohemian Rhapsody");
        var song = await r.Module.IdentifyAsync();
        Assert.Equal("Bohemian Rhapsody", song!.Title);
        Assert.Equal("Queen", song.Artist);
        Assert.Equal(0, r.Sampler.Calls); // no audio captured at all
        Assert.Equal(0, r.Provider.Calls);

        r.Media = Playing("Paused song") with { Status = MediaPlaybackStatus.Paused };
        Assert.Equal("Paused song", (await r.Module.IdentifyAsync())!.Title);
        r.Media = Playing("Gone") with { Status = MediaPlaybackStatus.Closed };
        Assert.Null(await r.Module.IdentifyAsync());
    }

    [Fact]
    public async Task Unconfigured_provider_falls_back_and_explains()
    {
        var r = new Rig(online: true);
        r.Provider.Configured = false; // enabled but no token
        Assert.Null(r.Module.ActiveProvider);
        Assert.Null(await r.Module.IdentifyAsync()); // nothing playing in media apps either
        Assert.Equal(0, r.Sampler.Calls);
        Assert.NotNull(r.States.Current);

        r.Settings.Update(s => s with { Music = s.Music with { UseMediaSession = false } });
        r.Media = Playing("X");
        Assert.Null(await r.Module.IdentifyAsync());
    }

    [Fact]
    public async Task Failures_and_no_match_are_reported()
    {
        var r = new Rig(online: true);
        r.Provider.Outcome = RecognitionOutcome.Fail("#900");
        Assert.Null(await r.Module.IdentifyAsync());
        Assert.Equal(IslandActivityKind.Media, r.States.Current!.Kind);
        r.Provider.Outcome = RecognitionOutcome.NotFound;
        Assert.Null(await r.Module.IdentifyAsync());
        Assert.Empty(r.Module.History);
    }

    [Fact]
    public async Task History_can_be_disabled_deleted_and_cleared()
    {
        var r = new Rig(online: true);
        r.Store.Rows.Add(Song("old"));
        await r.Module.StartAsync(default);
        Assert.Single(r.Module.History);

        r.Provider.Outcome = new RecognitionOutcome(RecognitionStatus.Found, Song("new"));
        await r.Module.IdentifyAsync();
        Assert.Equal(["new", "old"], r.Module.History.Select(s => s.Id));

        await r.Module.DeleteAsync("old");
        Assert.Equal(["new"], r.Store.Rows.Select(s => s.Id));

        await r.Module.ClearAsync();
        Assert.Empty(r.Module.History);
        Assert.Empty(r.Store.Rows);

        r.Settings.Update(s => s with { Music = s.Music with { KeepHistory = false } });
        r.Provider.Outcome = new RecognitionOutcome(RecognitionStatus.Found, Song("private"));
        await r.Module.IdentifyAsync();
        Assert.Empty(r.Store.Rows);
        Assert.Equal("private", r.Module.Last!.Id);
    }

    [Fact]
    public void Settings_are_normalized()
    {
        var m = SettingsNormalizer.Normalize(new AppSettings { Music = new MusicSettings { OnlineProvider = "shazam", ListenSeconds = 99 } }).Music;
        Assert.Equal(string.Empty, m.OnlineProvider);
        Assert.Equal(20, m.ListenSeconds);
        Assert.Equal("audd", SettingsNormalizer.Normalize(new AppSettings { Music = new MusicSettings { OnlineProvider = " AudD " } }).Music.OnlineProvider);
    }
}
