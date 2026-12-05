using Dynotch.Core.Lyrics;

namespace Dynotch.IntegrationTests;

/// <summary>LRCLIB with the example song from its own documentation (needs Internet; sends no user data).</summary>
public class LyricsIntegrationTests
{
    [Fact]
    public async Task Lrclib_returns_synced_lyrics_and_nothing_for_unknown_songs()
    {
        using var http = new HttpClient();
        var provider = new LrclibProvider(http);
        var doc = await provider.FindAsync(new LyricsQuery("I Want to Live", "Borislav Slavov", "Baldur's Gate 3 (Original Game Soundtrack)", TimeSpan.FromSeconds(233)), CancellationToken.None);
        Assert.NotNull(doc);
        Assert.True(doc!.Synced);
        Assert.Contains(doc.Lines, l => l.Text.Contains("breath", StringComparison.OrdinalIgnoreCase));

        var none = await provider.FindAsync(new LyricsQuery("zz-no-such-song-8C6E2F1A", "zz-nobody", null, TimeSpan.FromSeconds(100)), CancellationToken.None);
        Assert.Null(none);
    }
}
