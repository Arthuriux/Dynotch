using System.Text.RegularExpressions;

namespace Dynotch.Core.Lyrics;

/// <summary>
/// Turns what a player reports into a song title and artist that lyrics databases know. Browsers (YouTube and the
/// like) report the video title: "BURN IT DOWN (Official 4k Music Video) - Linkin Park", channel names such as
/// "LinkinParkVEVO" or "Linkin Park - Topic", and no album.
/// </summary>
public static partial class LyricsTitleCleaner
{
    // Bracketed tags that describe the upload, not the song. "Live", "Remix", "Acoustic"… are kept: they are other recordings.
    [GeneratedRegex(@"\s*[\(\[【「](?=[^\)\]】」]*\b(official|oficial|video|v[ií]deo|audio|lyrics?|letras?|visuali[sz]er|4k|hd|hq|mv|m/v|clip|explicit|remaster(ed)?|color coded|sub(titulado|s)?|subtitles?)\b)[^\)\]】」]*[\)\]】」]", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseTag();

    // "Song | Official Video", "Song // Lyrics"
    [GeneratedRegex(@"\s*(\||//)\s*.*$")]
    private static partial Regex PipeSuffix();

    // Bare trailing words: "Song Official Video", "Song (Lyrics)" already handled above.
    [GeneratedRegex(@"\s+(official\s+)?(music\s+)?(video|audio|lyric\s+video|lyrics)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingNoise();

    [GeneratedRegex(@"\s*(VEVO|\s-\sTopic|Official)$", RegexOptions.IgnoreCase)]
    private static partial Regex ChannelSuffix();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    public static LyricsQuery Clean(LyricsQuery query)
    {
        var artist = ChannelSuffix().Replace(query.Artist?.Trim() ?? string.Empty, string.Empty).Trim();
        var title = query.Title.Trim();
        title = NoiseTag().Replace(title, string.Empty);
        title = PipeSuffix().Replace(title, string.Empty);

        // "Title - Artist" or "Artist - Title" with the reported artist: keep the title part.
        var dash = title.Split([" - ", " – ", " — "], 2, StringSplitOptions.TrimEntries);
        if (dash.Length == 2)
        {
            if (artist.Length > 0 && SameName(dash[1], artist))
            {
                title = dash[0];
            }
            else if (artist.Length > 0 && SameName(dash[0], artist))
            {
                title = dash[1];
            }
            else if (artist.Length == 0)
            {
                // No artist from the player: the usual upload format is "Artist - Title".
                artist = dash[0];
                title = dash[1];
            }
        }

        title = TrailingNoise().Replace(NoiseTag().Replace(title, string.Empty), string.Empty);
        title = Spaces().Replace(title, " ").Trim().Trim('"', '“', '”', '\'');
        if (title.Length == 0)
        {
            title = query.Title.Trim();
        }

        return query with { Title = title, Artist = artist.Length > 0 ? artist : query.Artist };
    }

    private static bool SameName(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
}
