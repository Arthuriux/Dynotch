using System.Text;

namespace Dynotch.Infrastructure.Transfer;

/// <summary>Request line + headers of an HTTP/1.1 request, read with a size limit. Bytes read past the headers are
/// kept in <see cref="Leftover"/> (the start of the body).</summary>
public sealed class HttpRequestHead
{
    public required string Method { get; init; }

    /// <summary>Decoded path without the query string.</summary>
    public required string Path { get; init; }

    public required IReadOnlyDictionary<string, string> Query { get; init; }

    public required IReadOnlyDictionary<string, string> Headers { get; init; }

    public byte[] Leftover { get; init; } = [];

    public long? ContentLength =>
        Headers.TryGetValue("content-length", out var v) && long.TryParse(v, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? n
            : null;

    /// <summary>Returns null for malformed or oversized heads.</summary>
    public static async Task<HttpRequestHead?> ReadAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        var buffer = new byte[maxBytes];
        var count = 0;
        var end = -1;
        while (end < 0)
        {
            if (count == buffer.Length)
            {
                return null;
            }

            var read = await stream.ReadAsync(buffer.AsMemory(count), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            var searchFrom = Math.Max(0, count - 3);
            count += read;
            end = buffer.AsSpan(searchFrom, count - searchFrom).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
            {
                end += searchFrom;
            }
        }

        var head = Encoding.ASCII.GetString(buffer, 0, end);
        var leftover = buffer.AsSpan(end + 4, count - end - 4).ToArray();
        return Parse(head, leftover);
    }

    public static HttpRequestHead? Parse(string head, byte[]? leftover = null)
    {
        var lines = head.Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal) || first[0].Length is 0 or > 10)
        {
            return null;
        }

        var target = first[1];
        if (!target.StartsWith('/'))
        {
            return null;
        }

        var q = target.IndexOf('?', StringComparison.Ordinal);
        var rawPath = q >= 0 ? target[..q] : target;
        string path;
        try
        {
            path = Uri.UnescapeDataString(rawPath);
        }
        catch (UriFormatException)
        {
            return null;
        }

        if (path.Contains("..", StringComparison.Ordinal) || path.Contains('\\') || path.Contains('\0'))
        {
            return null;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                return null;
            }

            headers[line[..colon].Trim().ToLowerInvariant()] = line[(colon + 1)..].Trim();
        }

        return new HttpRequestHead
        {
            Method = first[0].ToUpperInvariant(),
            Path = path,
            Query = q >= 0 ? ParseForm(target[(q + 1)..]) : new Dictionary<string, string>(),
            Headers = headers,
            Leftover = leftover ?? [],
        };
    }

    /// <summary>Parses "a=1&amp;b=x%20y" (also application/x-www-form-urlencoded bodies).</summary>
    public static Dictionary<string, string> ParseForm(string? text)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in (text ?? string.Empty).Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            var key = Decode(eq >= 0 ? pair[..eq] : pair);
            var value = eq >= 0 ? Decode(pair[(eq + 1)..]) : string.Empty;
            if (key.Length > 0)
            {
                result[key] = value;
            }
        }

        return result;

        static string Decode(string s)
        {
            try
            {
                return Uri.UnescapeDataString(s.Replace('+', ' '));
            }
            catch (UriFormatException)
            {
                return string.Empty;
            }
        }
    }
}
