namespace Dynotch.Core.Music;

/// <summary>A song identified by Dynotch (kept in the history).</summary>
public sealed record RecognizedSong
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    public required string Artist { get; init; }

    public string? Album { get; init; }

    /// <summary>Display name of what identified it ("Windows media", "AudD").</summary>
    public required string Service { get; init; }

    /// <summary>Cover art: an https URL (online services) or null.</summary>
    public string? ArtworkUrl { get; init; }

    /// <summary>Direct links reported by the service, keyed by <see cref="SongLinks"/> constants.</summary>
    public IReadOnlyDictionary<string, string> Links { get; init; } = new Dictionary<string, string>();

    public DateTimeOffset RecognizedAt { get; init; }

    /// <summary>"Title — Artist · Album" for copying.</summary>
    public string Summary => string.IsNullOrWhiteSpace(Album) || Album == Title
        ? $"{Title} — {Artist}"
        : $"{Title} — {Artist} · {Album}";
}

/// <summary>A short mono clip of what the PC is playing.</summary>
public sealed record AudioClip(short[] Samples, int SampleRate)
{
    public TimeSpan Duration => TimeSpan.FromSeconds(SampleRate <= 0 ? 0 : (double)Samples.Length / SampleRate);

    /// <summary>True when (almost) nothing was playing: peak below ~-50 dBFS.</summary>
    public bool IsSilent => Samples.Length == 0 || Samples.Max(s => Math.Abs((int)s)) < 100;

    /// <summary>16-bit mono PCM WAV file.</summary>
    public byte[] ToWav()
    {
        var dataBytes = Samples.Length * 2;
        using var stream = new MemoryStream(44 + dataBytes);
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + dataBytes);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);          // PCM
        w.Write((short)1);          // mono
        w.Write(SampleRate);
        w.Write(SampleRate * 2);    // byte rate
        w.Write((short)2);          // block align
        w.Write((short)16);         // bits
        w.Write("data"u8);
        w.Write(dataBytes);
        foreach (var s in Samples)
        {
            w.Write(s);
        }

        w.Flush();
        return stream.ToArray();
    }
}

/// <summary>Records what the PC is playing (system audio loopback).</summary>
public interface ILoopbackSampler
{
    Task<AudioClip> CaptureAsync(TimeSpan duration, CancellationToken cancellationToken = default);
}

public enum RecognitionStatus
{
    Found,
    NotFound,
    Failed,
}

public sealed record RecognitionOutcome(RecognitionStatus Status, RecognizedSong? Song = null, string? Error = null)
{
    public static RecognitionOutcome NotFound { get; } = new(RecognitionStatus.NotFound);

    public static RecognitionOutcome Fail(string error) => new(RecognitionStatus.Failed, Error: error);
}

/// <summary>
/// Identifies a song from an audio clip. Implementations are interchangeable (spec §10: the provider must be
/// replaceable); online ones are opt-in and labeled (spec §43).
/// </summary>
public interface IMusicRecognitionProvider
{
    string Id { get; }

    string ServiceName { get; }

    bool RequiresInternet { get; }

    /// <summary>True when the provider can be used now (e.g. it has its API token).</summary>
    bool IsConfigured { get; }

    Task<RecognitionOutcome> IdentifyAsync(AudioClip clip, CancellationToken cancellationToken = default);
}

/// <summary>Persists the history (<c>RecognizedSongs</c> table).</summary>
public interface ISongHistoryStore
{
    Task<IReadOnlyList<RecognizedSong>> LoadAsync(CancellationToken cancellationToken = default);

    Task AddAsync(RecognizedSong song, CancellationToken cancellationToken = default);

    Task DeleteAsync(string id, CancellationToken cancellationToken = default);

    Task ClearAsync(CancellationToken cancellationToken = default);
}
