namespace Dynotch.Core.Music;

/// <summary>Links to open a song in Spotify, YouTube and Apple Music: the service's direct link when known,
/// otherwise a search on that service. Only https URLs are ever produced.</summary>
public static class SongLinks
{
    public const string Spotify = "spotify";
    public const string YouTube = "youtube";
    public const string AppleMusic = "apple_music";
    public const string SongPage = "song_link";

    public static string For(RecognizedSong song, string service)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (song.Links.TryGetValue(service, out var direct) && IsHttps(direct))
        {
            return direct;
        }

        var query = Uri.EscapeDataString($"{song.Title} {song.Artist}".Trim());
        return service switch
        {
            Spotify => "https://open.spotify.com/search/" + query,
            AppleMusic => "https://music.apple.com/search?term=" + query,
            _ => "https://www.youtube.com/results?search_query=" + query,
        };
    }

    public static bool IsHttps(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(uri.Host);
}
