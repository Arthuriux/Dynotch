using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Dynotch.Core.ScreenSearch;

/// <summary>Finds links in recognized text and matches search queries against OCR words.</summary>
public static partial class TextFinder
{
    /// <summary>Distinct http(s) links in <paramref name="text"/> ("www.x.com" becomes "https://www.x.com").</summary>
    public static IReadOnlyList<string> FindUrls(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var found = new List<string>();
        foreach (Match m in UrlPattern().Matches(text))
        {
            var candidate = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}', '"', '\'', '»');
            if (TryNormalizeUrl(candidate, out var url) && !found.Contains(url, StringComparer.OrdinalIgnoreCase))
            {
                found.Add(url);
            }
        }

        return found;
    }

    /// <summary>Accepts only absolute http/https URLs (or www.* hosts); everything else is rejected.</summary>
    public static bool TryNormalizeUrl(string? candidate, out string url)
    {
        url = string.Empty;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        var c = candidate.Trim();
        if (c.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            c = "https://" + c;
        }

        if (!Uri.TryCreate(c, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host)
            || !uri.Host.Contains('.'))
        {
            return false;
        }

        url = uri.AbsoluteUri;
        return true;
    }

    /// <summary>Indexes of the words that match the query (case and accent insensitive; every query term must
    /// match a consecutive word).</summary>
    public static IReadOnlyList<int> Match(IReadOnlyList<string> words, string? query)
    {
        var terms = Fold(query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0 || words.Count == 0)
        {
            return [];
        }

        var folded = words.Select(Fold).ToArray();
        var hits = new SortedSet<int>();
        for (var i = 0; i + terms.Length <= folded.Length; i++)
        {
            var ok = true;
            for (var t = 0; t < terms.Length && ok; t++)
            {
                var word = folded[i + t];
                // Single term: substring. Phrases: inner words exact, first word ends with, last starts with.
                ok = terms.Length == 1 ? word.Contains(terms[t], StringComparison.Ordinal)
                    : t == 0 ? word.EndsWith(terms[t], StringComparison.Ordinal)
                    : t == terms.Length - 1 ? word.StartsWith(terms[t], StringComparison.Ordinal)
                    : word == terms[t];
            }

            if (ok)
            {
                for (var t = 0; t < terms.Length; t++)
                {
                    hits.Add(i + t);
                }
            }
        }

        return hits.ToArray();
    }

    /// <summary>Web search URL for <paramref name="text"/> (whitespace collapsed, at most 500 characters).</summary>
    public static string SearchUrl(Dynotch.Core.Settings.WebSearchEngine engine, string text)
    {
        var query = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (query.Length > 500)
        {
            query = query[..500];
        }

        var q = Uri.EscapeDataString(query);
        return engine switch
        {
            Dynotch.Core.Settings.WebSearchEngine.Google => "https://www.google.com/search?q=" + q,
            Dynotch.Core.Settings.WebSearchEngine.DuckDuckGo => "https://duckduckgo.com/?q=" + q,
            _ => "https://www.bing.com/search?q=" + q,
        };
    }

    /// <summary>Lower case without diacritics.</summary>
    public static string Fold(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    [GeneratedRegex(@"(?:https?://|www\.)[^\s<>""'«»]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex UrlPattern();
}
