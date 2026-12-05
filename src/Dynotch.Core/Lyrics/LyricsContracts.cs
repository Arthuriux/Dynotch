namespace Dynotch.Core.Lyrics;

/// <summary>
/// One lyrics line; <see cref="Time"/> is null in unsynced (plain) lyrics. <see cref="Words"/> is set only when the
/// source has word timing (enhanced LRC): the pieces, in order, whose texts joined make <see cref="Text"/>.
/// </summary>
public sealed record LyricLine(TimeSpan? Time, string Text, IReadOnlyList<LyricWord>? Words = null)
{
    /// <summary>Index of the word being sung at <paramref name="position"/>; -1 before the first word or without word timing.</summary>
    public int WordIndexAt(TimeSpan position)
    {
        if (Words is not { Count: > 0 } words)
        {
            return -1;
        }

        var found = -1;
        for (var i = 0; i < words.Count && words[i].Time <= position; i++)
        {
            found = i;
        }

        return found;
    }
}

/// <summary>One timed piece of a line (karaoke); <see cref="Text"/> keeps its spaces.</summary>
public sealed record LyricWord(TimeSpan Time, string Text);

/// <summary>Lyrics of one track. Synced lyrics have a time on every line, sorted.</summary>
public sealed record LyricsDocument(IReadOnlyList<LyricLine> Lines, bool Synced, string Source)
{
    /// <summary>Index of the line being sung at <paramref name="position"/>; -1 before the first line or when unsynced.</summary>
    public int IndexAt(TimeSpan position)
    {
        if (!Synced || Lines.Count == 0)
        {
            return -1;
        }

        // Binary search for the last line whose time is <= position.
        int lo = 0, hi = Lines.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (Lines[mid].Time!.Value <= position)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return found;
    }

    /// <summary>
    /// Time of the next change after <paramref name="position"/>: the next word of the current line when it has word
    /// timing, otherwise the next line; null after the last one.
    /// </summary>
    public TimeSpan? NextChangeAfter(TimeSpan position)
    {
        if (!Synced)
        {
            return null;
        }

        var index = IndexAt(position);
        TimeSpan? nextLine = index + 1 < Lines.Count ? Lines[index + 1].Time : null;
        if (index >= 0 && Lines[index].Words is { } words)
        {
            foreach (var word in words)
            {
                if (word.Time > position)
                {
                    return nextLine is { } l && l < word.Time ? l : word.Time;
                }
            }
        }

        return nextLine;
    }
}

/// <summary>What is playing, as the lyrics providers see it.</summary>
public sealed record LyricsQuery(string Title, string? Artist, string? Album, TimeSpan Duration);

/// <summary>
/// A lyrics source (spec §9: decoupled provider architecture). Providers are tried in order; the first document wins.
/// Online providers are only used when the user enabled them.
/// </summary>
public interface ILyricsProvider
{
    string Id { get; }

    /// <summary>True when the provider sends the query over the Internet.</summary>
    bool IsOnline { get; }

    /// <summary>Lyrics of the track, or null when this provider has none. Must not throw for "not found".</summary>
    Task<LyricsDocument?> FindAsync(LyricsQuery query, CancellationToken cancellationToken);
}
