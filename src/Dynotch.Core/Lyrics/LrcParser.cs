using System.Globalization;
using System.Text.RegularExpressions;

namespace Dynotch.Core.Lyrics;

/// <summary>
/// Parses LRC lyrics: "[mm:ss.xx] text" lines, several time tags per line, an "[offset:±ms]" tag, and metadata tags
/// ([ar:], [ti:]…) that are ignored. Word timing ("&lt;mm:ss.xx&gt;", enhanced LRC) becomes <see cref="LyricLine.Words"/>. Text without any time tag is
/// returned as plain (unsynced) lyrics.
/// </summary>
public static partial class LrcParser
{
    [GeneratedRegex(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex TimeTag();

    [GeneratedRegex(@"^\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetTag();

    [GeneratedRegex(@"^\[[a-zA-Z#]+:[^\]]*\]\s*$")]
    private static partial Regex MetaTag();

    [GeneratedRegex(@"<(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?>")]
    private static partial Regex WordTag();

    public static LyricsDocument? Parse(string? text, string source)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var offset = TimeSpan.Zero;
        var timed = new List<LyricLine>();
        var plain = new List<LyricLine>();

        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (OffsetTag().Match(line) is { Success: true } o && int.TryParse(o.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ms))
            {
                // LRC: a positive offset shows lyrics sooner.
                offset = TimeSpan.FromMilliseconds(-ms);
                continue;
            }

            var tags = TimeTag().Matches(line);
            if (tags.Count == 0)
            {
                if (!MetaTag().IsMatch(line))
                {
                    plain.Add(new LyricLine(null, WordTag().Replace(line, string.Empty).Trim()));
                }

                continue;
            }

            // Text follows the last leading time tag.
            var last = tags[^1];
            var body = line[(last.Index + last.Length)..];
            var lyric = WordTag().Replace(body, string.Empty).Trim();
            foreach (Match tag in tags)
            {
                var time = ToTime(tag);
                timed.Add(new LyricLine(time, lyric, Words(body, time)));
            }
        }

        if (timed.Count > 0)
        {
            var lines = timed
                .Select(l => l with
                {
                    Time = Shift(l.Time!.Value, offset),
                    Words = l.Words?.Select(w => w with { Time = Shift(w.Time, offset) }).ToList(),
                })
                .OrderBy(l => l.Time)
                .ToList();
            return new LyricsDocument(lines, Synced: true, source);
        }

        // Plain text: drop leading/trailing blank lines.
        var start = plain.FindIndex(l => l.Text.Length > 0);
        var end = plain.FindLastIndex(l => l.Text.Length > 0);
        return start < 0 ? null : new LyricsDocument(plain.GetRange(start, end - start + 1), Synced: false, source);
    }

    private static TimeSpan Shift(TimeSpan time, TimeSpan offset) => time + offset < TimeSpan.Zero ? TimeSpan.Zero : time + offset;

    /// <summary>
    /// Enhanced LRC: "&lt;mm:ss.xx&gt;" before each word gives the time it is sung. Text before the first word tag
    /// starts with the line. Null when the line has no word tags. Tags whose time goes backwards are ignored
    /// (the word joins the previous one) so the words stay in order.
    /// </summary>
    private static List<LyricWord>? Words(string body, TimeSpan lineTime)
    {
        var tags = WordTag().Matches(body);
        if (tags.Count == 0)
        {
            return null;
        }

        var words = new List<LyricWord>();
        var lead = body[..tags[0].Index].TrimStart();
        if (lead.Length > 0)
        {
            words.Add(new LyricWord(lineTime, lead));
        }

        for (var i = 0; i < tags.Count; i++)
        {
            var start = tags[i].Index + tags[i].Length;
            var end = i + 1 < tags.Count ? tags[i + 1].Index : body.Length;
            var text = body[start..end];
            if (i == 0 && lead.Length == 0)
            {
                text = text.TrimStart();
            }

            if (i == tags.Count - 1)
            {
                text = text.TrimEnd();
            }

            if (text.Length == 0)
            {
                continue; // a closing tag ("…word <01:02.30>") marks the end of the line, not a word
            }

            var time = ToTime(tags[i]);
            if (words.Count > 0 && time < words[^1].Time)
            {
                words[^1] = words[^1] with { Text = words[^1].Text + text };
            }
            else
            {
                words.Add(new LyricWord(time, text));
            }
        }

        return words.Count > 0 ? words : null;
    }

    private static TimeSpan ToTime(Match tag)
    {
        var minutes = int.Parse(tag.Groups[1].Value, CultureInfo.InvariantCulture);
        var seconds = int.Parse(tag.Groups[2].Value, CultureInfo.InvariantCulture);
        var fraction = tag.Groups[3].Success ? tag.Groups[3].Value : "0";
        // ".5" = 500 ms, ".05" = 50 ms, ".005" = 5 ms.
        var ms = int.Parse(fraction.PadRight(3, '0'), CultureInfo.InvariantCulture);
        return new TimeSpan(0, 0, minutes, seconds, ms);
    }
}
