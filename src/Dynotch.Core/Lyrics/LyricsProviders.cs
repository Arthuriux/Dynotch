using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Dynotch.Core.Lyrics;

/// <summary>
/// Local .lrc files (offline). Looks in the lyrics folder for "Artist - Title.lrc", "Title - Artist.lrc",
/// "Artist\Title.lrc" or "Title.lrc" (case-insensitive, invalid file-name characters replaced by "_").
/// </summary>
public sealed class LocalLrcProvider(Func<string> folder) : ILyricsProvider
{
    public const string ProviderId = "local";

    public string Id => ProviderId;

    public bool IsOnline => false;

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Lyrics");

    public async Task<LyricsDocument?> FindAsync(LyricsQuery query, CancellationToken cancellationToken)
    {
        var root = folder();
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return null;
        }

        foreach (var candidate in Candidates(query))
        {
            var path = Path.Combine(root, candidate);
            if (File.Exists(path))
            {
                var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
                if (LrcParser.Parse(text, ProviderId) is { } doc)
                {
                    return doc;
                }
            }
        }

        return null;
    }

    public static IEnumerable<string> Candidates(LyricsQuery query)
    {
        var title = Safe(query.Title);
        if (title.Length == 0)
        {
            yield break;
        }

        var artist = Safe(query.Artist);
        if (artist.Length > 0)
        {
            yield return $"{artist} - {title}.lrc";
            yield return $"{title} - {artist}.lrc";
            yield return Path.Combine(artist, $"{title}.lrc");
        }

        yield return $"{title}.lrc";
    }

    private static string Safe(string? name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string((name ?? string.Empty).Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}

/// <summary>
/// LRCLIB (lrclib.net), a free lyrics database without API keys. Sends title, artist, album and duration; used only
/// when the user turned online lyrics on (spec §43). Exact match first (/api/get), then a search close in duration.
/// </summary>
public sealed class LrclibProvider(HttpClient http) : ILyricsProvider
{
    public const string ProviderId = "lrclib";

    private static readonly Uri Base = new("https://lrclib.net/api/");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    public string Id => ProviderId;

    public bool IsOnline => true;

    public async Task<LyricsDocument?> FindAsync(LyricsQuery query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.Title) || string.IsNullOrWhiteSpace(query.Artist))
        {
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        var token = timeout.Token;

        var exact = new Dictionary<string, string?>
        {
            ["track_name"] = query.Title,
            ["artist_name"] = query.Artist,
            ["album_name"] = query.Album,
            ["duration"] = query.Duration > TimeSpan.Zero ? ((int)Math.Round(query.Duration.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
        };
        if (!string.IsNullOrWhiteSpace(query.Album) && query.Duration > TimeSpan.Zero)
        {
            var record = await GetAsync<LrclibRecord>("get", exact, token).ConfigureAwait(false);
            if (ToDocument(record) is { } doc)
            {
                return doc;
            }
        }

        var results = await GetAsync<LrclibRecord[]>("search", new() { ["track_name"] = query.Title, ["artist_name"] = query.Artist }, token).ConfigureAwait(false);
        if (results is null)
        {
            return null;
        }

        // Closest duration (within 3 s when known), synced lyrics preferred.
        var best = results
            .Where(r => !r.Instrumental && (query.Duration <= TimeSpan.Zero || Math.Abs(r.Duration - query.Duration.TotalSeconds) <= 3))
            .OrderByDescending(r => !string.IsNullOrWhiteSpace(r.SyncedLyrics))
            .ThenBy(r => query.Duration > TimeSpan.Zero ? Math.Abs(r.Duration - query.Duration.TotalSeconds) : 0)
            .FirstOrDefault();
        if (best is not null)
        {
            return ToDocument(best);
        }

        // A different length (a music video with an intro, a live cut): the words are right but the timing is not,
        // so they are shown without sync rather than out of step.
        var nearest = results
            .Where(r => !r.Instrumental)
            .OrderBy(r => Math.Abs(r.Duration - query.Duration.TotalSeconds))
            .FirstOrDefault();
        return ToDocument(nearest) is { } words ? Unsynced(words) : null;
    }

    private static LyricsDocument Unsynced(LyricsDocument doc) =>
        doc.Synced ? doc with { Lines = doc.Lines.Select(l => l with { Time = null }).ToList(), Synced = false } : doc;

    private async Task<T?> GetAsync<T>(string endpoint, Dictionary<string, string?> parameters, CancellationToken token) where T : class
    {
        var queryString = string.Join('&', parameters
            .Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value!)}"));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Base, $"{endpoint}?{queryString}"));
        // LRCLIB asks clients to identify themselves; only the app name and version are sent.
        request.Headers.UserAgent.ParseAdd($"Dynotch/{typeof(LrclibProvider).Assembly.GetName().Version?.ToString(3) ?? "1.0"}");
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(token).ConfigureAwait(false);
    }

    private static LyricsDocument? ToDocument(LrclibRecord? record)
    {
        if (record is null || record.Instrumental)
        {
            return null;
        }

        return LrcParser.Parse(record.SyncedLyrics, ProviderId) is { Synced: true } synced
            ? synced
            : LrcParser.Parse(record.PlainLyrics, ProviderId);
    }

    internal sealed record LrclibRecord(
        [property: JsonPropertyName("duration")] double Duration,
        [property: JsonPropertyName("instrumental")] bool Instrumental,
        [property: JsonPropertyName("plainLyrics")] string? PlainLyrics,
        [property: JsonPropertyName("syncedLyrics")] string? SyncedLyrics);
}
