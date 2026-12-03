using System.Text.Json;

namespace Dynotch.Core.Music;

/// <summary>
/// Parses responses of the AudD recognition API (docs.audd.io): <c>{"status":"success","result":{...}}</c> with
/// <c>artist</c>, <c>title</c>, <c>album</c>, <c>song_link</c> and the optional <c>apple_music</c> / <c>spotify</c>
/// blocks; <c>result</c> is null when nothing matched. Never throws on unexpected JSON.
/// </summary>
public static class AudDResponse
{
    public const string ServiceName = "AudD";

    public static RecognitionOutcome Parse(string json, DateTimeOffset now)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return RecognitionOutcome.Fail("unexpected response");
            }

            var status = Str(root, "status");
            if (!string.Equals(status, "success", StringComparison.OrdinalIgnoreCase))
            {
                // The error object is not formally documented: read the usual fields defensively.
                var code = root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
                    ? (Str(error, "error_code") ?? (error.TryGetProperty("error_code", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetRawText() : null))
                    : null;
                var message = error.ValueKind == JsonValueKind.Object ? Str(error, "error_message") : null;
                return RecognitionOutcome.Fail(code is null ? message ?? "error" : $"#{code} {message}".Trim());
            }

            if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
            {
                return RecognitionOutcome.NotFound;
            }

            var title = Str(result, "title");
            var artist = Str(result, "artist");
            if (string.IsNullOrWhiteSpace(title))
            {
                return RecognitionOutcome.NotFound;
            }

            var links = new Dictionary<string, string>();
            string? artwork = null;
            AddLink(links, SongLinks.SongPage, Str(result, "song_link"));

            if (result.TryGetProperty("spotify", out var spotify) && spotify.ValueKind == JsonValueKind.Object)
            {
                if (spotify.TryGetProperty("external_urls", out var urls) && urls.ValueKind == JsonValueKind.Object)
                {
                    AddLink(links, SongLinks.Spotify, Str(urls, "spotify"));
                }

                if (spotify.TryGetProperty("album", out var album) && album.ValueKind == JsonValueKind.Object
                    && album.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
                {
                    // Largest first in the API; pick a ~300 px one when present.
                    var urlsBySize = images.EnumerateArray()
                        .Where(i => i.ValueKind == JsonValueKind.Object)
                        .Select(i => (Url: Str(i, "url"), Width: i.TryGetProperty("width", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetInt32() : 0))
                        .Where(i => SongLinks.IsHttps(i.Url))
                        .OrderBy(i => Math.Abs(i.Width - 300))
                        .ToList();
                    artwork = urlsBySize.FirstOrDefault().Url;
                }
            }

            if (result.TryGetProperty("apple_music", out var apple) && apple.ValueKind == JsonValueKind.Object)
            {
                AddLink(links, SongLinks.AppleMusic, Str(apple, "url"));
                if (artwork is null && apple.TryGetProperty("artwork", out var art) && art.ValueKind == JsonValueKind.Object
                    && Str(art, "url") is { } template)
                {
                    var url = template.Replace("{w}", "300", StringComparison.Ordinal).Replace("{h}", "300", StringComparison.Ordinal);
                    artwork = SongLinks.IsHttps(url) ? url : null;
                }
            }

            var song = new RecognizedSong
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = title.Trim(),
                Artist = string.IsNullOrWhiteSpace(artist) ? "—" : artist.Trim(),
                Album = Str(result, "album")?.Trim() is { Length: > 0 } a ? a : null,
                Service = ServiceName,
                ArtworkUrl = artwork,
                Links = links,
                RecognizedAt = now,
            };
            return new RecognitionOutcome(RecognitionStatus.Found, song);
        }
        catch (JsonException)
        {
            return RecognitionOutcome.Fail("invalid response");
        }
    }

    private static void AddLink(Dictionary<string, string> links, string key, string? url)
    {
        if (SongLinks.IsHttps(url))
        {
            links[key] = url!;
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
