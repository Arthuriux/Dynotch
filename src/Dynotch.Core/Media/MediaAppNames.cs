namespace Dynotch.Core.Media;

/// <summary>Turns media session source ids (AUMIDs / executables) into short display names.</summary>
public static class MediaAppNames
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msedge"] = "Microsoft Edge",
        ["chrome"] = "Google Chrome",
        ["firefox"] = "Firefox",
        ["brave"] = "Brave",
        ["opera"] = "Opera",
        ["vivaldi"] = "Vivaldi",
        ["spotify"] = "Spotify",
        ["vlc"] = "VLC",
        ["foobar2000"] = "foobar2000",
        ["musicbee"] = "MusicBee",
        ["itunes"] = "iTunes",
        ["zunemusic"] = "Media Player",
        ["zunevideo"] = "Movies & TV",
        ["discord"] = "Discord",
        ["tidal"] = "TIDAL",
        ["deezer"] = "Deezer",
    };

    /// <example>"Spotify.exe" → "Spotify"; "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" → "Spotify";
    /// "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic" → "Media Player".</example>
    public static string Friendly(string? sourceAppId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId))
        {
            return string.Empty;
        }

        var id = sourceAppId.Trim();

        // Packaged apps: "<PackageFamilyName>!<AppId>".
        var bang = id.LastIndexOf('!');
        if (bang >= 0 && bang < id.Length - 1)
        {
            id = id[(bang + 1)..];
        }

        // Win32: path or "<name>.exe".
        const char Backslash = (char)92;
        var slash = id.LastIndexOfAny(['/', Backslash]);
        if (slash >= 0)
        {
            id = id[(slash + 1)..];
        }

        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            id = id[..^4];
        }

        // Dotted identifiers ("Microsoft.ZuneMusic", "App.Name"): keep the last segment.
        var dot = id.LastIndexOf('.');
        if (dot >= 0 && dot < id.Length - 1)
        {
            id = id[(dot + 1)..];
        }

        if (Known.TryGetValue(id, out var known))
        {
            return known;
        }

        return id.Length > 0 ? char.ToUpperInvariant(id[0]) + id[1..] : sourceAppId;
    }
}
