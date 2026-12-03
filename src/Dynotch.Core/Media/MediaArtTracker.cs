namespace Dynotch.Core.Media;

/// <summary>
/// Decides which cover art belongs to the current track.
/// </summary>
/// <remarks>
/// Players (browsers especially) often publish the new title before the new artwork, or keep exposing the
/// previous item's artwork when the new one has none. Identical bytes reported for a <em>different</em> track of a
/// <em>different</em> (or unknown) album are therefore treated as leftovers and dropped. Unchanged art keeps the same
/// array instance so the UI can skip re-decoding it.
/// </remarks>
public sealed class MediaArtTracker
{
    private string? _trackKey;
    private string? _album;
    private byte[]? _art;
    private byte[]? _rejected;

    /// <param name="trackKey">Identity of the track the candidate was read for.</param>
    /// <param name="album">Album of that track (null/empty when unknown).</param>
    /// <param name="candidate">Artwork the player currently exposes.</param>
    /// <returns>The art to display, or null.</returns>
    public byte[]? Resolve(string trackKey, string? album, byte[]? candidate)
    {
        if (candidate is { Length: > 0 })
        {
            if (_art is not null && candidate.AsSpan().SequenceEqual(_art))
            {
                if (trackKey == _trackKey || SameAlbum(album))
                {
                    return Remember(trackKey, album, _art);
                }

                _rejected = _art; // previous track's art leaking into this one
                return Remember(trackKey, album, null);
            }

            if (_rejected is not null && candidate.AsSpan().SequenceEqual(_rejected))
            {
                return Remember(trackKey, album, null);
            }

            _rejected = null;
            return Remember(trackKey, album, candidate);
        }

        return Remember(trackKey, album, null);
    }

    /// <summary>Forget everything (e.g. the media session changed app).</summary>
    public void Reset()
    {
        _trackKey = null;
        _album = null;
        _art = null;
        _rejected = null;
    }

    private bool SameAlbum(string? album) =>
        !string.IsNullOrWhiteSpace(album) && string.Equals(album, _album, StringComparison.Ordinal);

    private byte[]? Remember(string trackKey, string? album, byte[]? art)
    {
        _trackKey = trackKey;
        _album = album;
        _art = art;
        return art;
    }
}
