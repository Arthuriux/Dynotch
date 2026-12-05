namespace Dynotch.Core.Lyrics;

/// <summary>One lyrics line; <see cref="Time"/> is null in unsynced (plain) lyrics.</summary>
public sealed record LyricLine(TimeSpan? Time, string Text);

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

    /// <summary>Time of the next line change after <paramref name="position"/>, or null after the last line.</summary>
    public TimeSpan? NextChangeAfter(TimeSpan position)
    {
        if (!Synced)
        {
            return null;
        }

        var next = IndexAt(position) + 1;
        return next < Lines.Count ? Lines[next].Time : null;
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
