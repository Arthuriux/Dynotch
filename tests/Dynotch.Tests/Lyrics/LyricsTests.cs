using Dynotch.Core.Abstractions;
using Dynotch.Core.Lyrics;
using Dynotch.Core.Media;
using Dynotch.Core.Settings;

namespace Dynotch.Tests.Lyrics;

public class LrcParserTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Parses_times_sorts_and_ignores_metadata()
    {
        var doc = LrcParser.Parse("[ar:Artist]\n[ti:Song]\n[00:12.50]Second\n[00:01.00]First\n[01:02.345]Third", "t")!;
        Assert.True(doc.Synced);
        Assert.Equal(["First", "Second", "Third"], doc.Lines.Select(l => l.Text));
        Assert.Equal([S(1), S(12.5), S(62.345)], doc.Lines.Select(l => l.Time!.Value));
    }

    [Fact]
    public void Repeated_tags_offset_and_word_timing()
    {
        var doc = LrcParser.Parse("[offset:+500]\n[00:10.00][00:20.00]Chorus <00:10.20>word\n[00:15.00]", "t")!;
        Assert.Equal(3, doc.Lines.Count);
        Assert.Equal(S(9.5), doc.Lines[0].Time);
        Assert.Equal("Chorus word", doc.Lines[0].Text);
        Assert.Equal(string.Empty, doc.Lines[1].Text); // instrumental gap
        Assert.Equal(S(19.5), doc.Lines[2].Time);
    }

    [Fact]
    public void Plain_text_is_unsynced_and_trimmed()
    {
        var doc = LrcParser.Parse("\n\nLine one\n\nLine two\n\n", "t")!;
        Assert.False(doc.Synced);
        Assert.Equal(["Line one", "", "Line two"], doc.Lines.Select(l => l.Text));
        Assert.Equal(-1, doc.IndexAt(S(5)));
        Assert.Null(LrcParser.Parse("   ", "t"));
        Assert.Null(LrcParser.Parse(null, "t"));
    }

    [Fact]
    public void Active_line_and_next_change()
    {
        var doc = LrcParser.Parse("[00:05.00]a\n[00:10.00]b\n[00:20.00]c", "t")!;
        Assert.Equal(-1, doc.IndexAt(S(4.9)));
        Assert.Equal(0, doc.IndexAt(S(5)));
        Assert.Equal(1, doc.IndexAt(S(19.99)));
        Assert.Equal(2, doc.IndexAt(S(300)));
        Assert.Equal(S(5), doc.NextChangeAfter(S(0)));
        Assert.Equal(S(20), doc.NextChangeAfter(S(10)));
        Assert.Null(doc.NextChangeAfter(S(25)));
    }

    [Fact]
    public void Local_file_names_are_safe()
    {
        var names = LocalLrcProvider.Candidates(new LyricsQuery("Who? / What", "AC/DC", null, TimeSpan.Zero)).ToList();
        Assert.Equal("AC_DC - Who_ _ What.lrc", names[0]);
        Assert.Contains(Path.Combine("AC_DC", "Who_ _ What.lrc"), names);
        Assert.Equal("Who_ _ What.lrc", names[^1]);
        Assert.Empty(LocalLrcProvider.Candidates(new LyricsQuery(" ", "x", null, TimeSpan.Zero)));
    }
}

public class LyricsModuleTests
{
    private sealed class NullStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class FakeMedia : IMediaProvider
    {
        public MediaSnapshot? Current { get; set; }
        public event EventHandler<MediaSnapshot?>? Changed;

        public void Push(MediaSnapshot? s)
        {
            Current = s;
            Changed?.Invoke(this, s);
        }

        public Task StartAsync(CancellationToken c = default) => Task.CompletedTask;
        public Task<bool> PlayPauseAsync(CancellationToken c = default) => Task.FromResult(true);
        public Task<bool> NextAsync(CancellationToken c = default) => Task.FromResult(true);
        public Task<bool> PreviousAsync(CancellationToken c = default) => Task.FromResult(true);
        public Task<bool> SeekAsync(TimeSpan p, CancellationToken c = default) => Task.FromResult(true);
        public Task<bool> SetShuffleAsync(bool e, CancellationToken c = default) => Task.FromResult(true);
        public Task<bool> SetRepeatAsync(MediaRepeatMode m, CancellationToken c = default) => Task.FromResult(true);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeLyrics(string id, bool online, Func<LyricsQuery, LyricsDocument?> answer) : ILyricsProvider
    {
        public int Calls { get; private set; }
        public string Id => id;
        public bool IsOnline => online;

        public Task<LyricsDocument?> FindAsync(LyricsQuery query, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(answer(query));
        }
    }

    private static MediaSnapshot Snap(string title) =>
        new("App", title, "Artist", "Album", MediaPlaybackStatus.Playing, TimeSpan.Zero, TimeSpan.FromMinutes(3),
            DateTimeOffset.UnixEpoch, 1, null, null, MediaCapabilities.Seek, null);

    private static LyricsDocument Doc(string text) => LrcParser.Parse($"[00:01.00]{text}", "fake")!;

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task Online_provider_only_when_enabled_and_results_are_cached()
    {
        var settings = new SettingsService(new NullStore(), TimeProvider.System);
        var media = new FakeMedia();
        var local = new FakeLyrics("local", false, q => q.Title == "Local song" ? Doc("from file") : null);
        var online = new FakeLyrics("online", true, _ => Doc("from web"));
        using var module = new LyricsModule(media, [local, online], settings);
        await module.StartAsync(CancellationToken.None);
        Assert.Equal(LyricsState.Idle, module.State);

        media.Push(Snap("Local song"));
        await WaitFor(() => module.State == LyricsState.Found);
        Assert.Equal("from file", module.Current!.Lines[0].Text);

        media.Push(Snap("Other"));
        await WaitFor(() => module.State == LyricsState.NotFound);
        Assert.Equal(0, online.Calls); // online is opt-in

        settings.Update(s => s with { Lyrics = s.Lyrics with { OnlineProvider = true } });
        await WaitFor(() => module.State == LyricsState.Found);
        Assert.Equal("from web", module.Current!.Lines[0].Text);

        // Changing the sources cleared the cache; after one more lookup a song is served from the cache.
        media.Push(Snap("Local song"));
        await WaitFor(() => module.Current?.Lines[0].Text == "from file");
        media.Push(Snap("Other"));
        await WaitFor(() => module.Current?.Lines[0].Text == "from web");
        var localCalls = local.Calls;
        var onlineCalls = online.Calls;
        media.Push(Snap("Local song"));
        await WaitFor(() => module.Current?.Lines[0].Text == "from file");
        media.Push(Snap("Other"));
        await WaitFor(() => module.Current?.Lines[0].Text == "from web");
        Assert.Equal(localCalls, local.Calls);
        Assert.Equal(onlineCalls, online.Calls);
    }

    [Fact]
    public async Task Disabled_lyrics_and_failing_providers()
    {
        var settings = new SettingsService(new NullStore(), TimeProvider.System);
        var media = new FakeMedia();
        var broken = new FakeLyrics("broken", false, _ => throw new IOException("disk"));
        var good = new FakeLyrics("good", false, _ => Doc("ok"));
        using var module = new LyricsModule(media, [broken, good], settings);
        await module.StartAsync(CancellationToken.None);

        media.Push(Snap("Song"));
        await WaitFor(() => module.State == LyricsState.Found); // the next provider still answers

        settings.Update(s => s with { Lyrics = s.Lyrics with { Enabled = false } });
        await WaitFor(() => module.State == LyricsState.Off);
        Assert.Null(module.Current);
    }
}

public class LyricsTitleCleanerTests
{
    [Theory]
    [InlineData("BURN IT DOWN (Official 4k Music Video) - Linkin Park", "Linkin Park", "BURN IT DOWN", "Linkin Park")]
    [InlineData("Linkin Park - Numb [Official Music Video]", "Linkin Park", "Numb", "Linkin Park")]
    [InlineData("Numb (Official Audio)", "Linkin Park - Topic", "Numb", "Linkin Park")]
    [InlineData("Bad Bunny - Tití Me Preguntó (Video Oficial)", "", "Tití Me Preguntó", "Bad Bunny")]
    [InlineData("Song Name | Official Video", "Artist", "Song Name", "Artist")]
    [InlineData("Shape of You [Lyrics]", "EdSheeranVEVO", "Shape of You", "EdSheeran")]
    [InlineData("In the End (Live in Texas)", "Linkin Park", "In the End (Live in Texas)", "Linkin Park")]
    [InlineData("Paint It Black (Remastered 2002)", "The Rolling Stones", "Paint It Black", "The Rolling Stones")]
    [InlineData("Plain Song", "Artist", "Plain Song", "Artist")]
    public void Cleans_video_titles(string title, string artist, string expectedTitle, string expectedArtist)
    {
        var q = LyricsTitleCleaner.Clean(new LyricsQuery(title, artist, null, TimeSpan.Zero));
        Assert.Equal(expectedTitle, q.Title);
        Assert.Equal(expectedArtist, q.Artist);
    }
}

public class LyricsTintTests
{
    [Fact]
    public void Colorful_covers_get_the_same_strength_whatever_their_brightness()
    {
        var darkRed = LyricsTint.From(new Dynotch.Core.Themes.ThemeColor(255, 90, 10, 10))!.Value;
        var brightRed = LyricsTint.From(new Dynotch.Core.Themes.ThemeColor(255, 250, 120, 120))!.Value;
        Assert.Equal(darkRed, brightRed); // same hue → same background

        var blue = LyricsTint.From(new Dynotch.Core.Themes.ThemeColor(255, 30, 60, 200))!.Value;
        Assert.True(blue.B > blue.R && blue.B > blue.G);
    }

    [Theory]
    [InlineData(0, 0, 0)]       // black thumbnail
    [InlineData(128, 128, 128)] // gray
    [InlineData(70, 72, 75)]    // near-gray
    [InlineData(250, 250, 250)] // white
    [InlineData(10, 8, 12)]     // almost black
    public void Covers_without_a_clear_color_use_the_theme(byte r, byte g, byte b) =>
        Assert.Null(LyricsTint.From(new Dynotch.Core.Themes.ThemeColor(255, r, g, b)));
}

public class KaraokeTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Enhanced_lrc_gives_word_times_and_keeps_the_line_text()
    {
        var doc = LrcParser.Parse("[00:10.00]<00:10.00>Hello <00:10.50>bright <00:11.20>world<00:12.00>\n[00:13.00]Plain line", "t")!;
        var line = doc.Lines[0];
        Assert.Equal("Hello bright world", line.Text);
        Assert.Equal(["Hello ", "bright ", "world"], line.Words!.Select(w => w.Text));
        Assert.Equal([S(10), S(10.5), S(11.2)], line.Words!.Select(w => w.Time));
        Assert.Null(doc.Lines[1].Words); // no word tags: line-level highlighting only
    }

    [Fact]
    public void Text_before_the_first_word_tag_starts_with_the_line_and_offset_moves_words()
    {
        var doc = LrcParser.Parse("[offset:+1000]\n[00:05.00]Oh <00:05.40>yeah", "t")!;
        var words = doc.Lines[0].Words!;
        Assert.Equal(["Oh ", "yeah"], words.Select(w => w.Text));
        Assert.Equal([S(4), S(4.4)], words.Select(w => w.Time));
    }

    [Fact]
    public void Backwards_word_time_joins_the_previous_word()
    {
        var words = LrcParser.Parse("[00:05.00]<00:05.00>a <00:06.00>b <00:05.50>c", "t")!.Lines[0].Words!;
        Assert.Equal(["a ", "b c"], words.Select(w => w.Text));
    }

    [Fact]
    public void Word_index_and_next_change_follow_the_words()
    {
        var doc = LrcParser.Parse("[00:10.00]<00:10.00>one <00:11.00>two <00:12.00>three\n[00:14.00]next", "t")!;
        var line = doc.Lines[0];
        Assert.Equal(-1, line.WordIndexAt(S(9)));
        Assert.Equal(0, line.WordIndexAt(S(10.5)));
        Assert.Equal(2, line.WordIndexAt(S(13)));
        Assert.Equal(S(11), doc.NextChangeAfter(S(10.5))); // next word
        Assert.Equal(S(14), doc.NextChangeAfter(S(12.5))); // last word sung: next line
        Assert.Equal(S(10), doc.NextChangeAfter(S(5)));    // before the first line
        Assert.Null(doc.NextChangeAfter(S(20)));
    }
}
