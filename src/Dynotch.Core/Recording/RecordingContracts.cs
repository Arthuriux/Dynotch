namespace Dynotch.Core.Recording;

/// <summary>What is recorded (spec §14).</summary>
public enum CaptureTarget
{
    /// <summary>The monitor under the mouse pointer.</summary>
    CurrentScreen,

    /// <summary>A monitor chosen by the user.</summary>
    Monitor,

    /// <summary>A single window (chosen in the system picker).</summary>
    Window,

    /// <summary>A rectangle drawn by the user on one monitor.</summary>
    Region,
}

public enum CaptureAudio
{
    None,
    System,
    Microphone,
    Both,
}

public enum RecordingQuality
{
    Standard,
    High,
    Maximum,
}

/// <summary>
/// A resolved capture source. Platform code derives from it to carry the native handle (monitor, window item, crop).
/// </summary>
public class CaptureSource
{
    public CaptureSource(CaptureTarget kind, string displayName)
    {
        Kind = kind;
        DisplayName = displayName ?? string.Empty;
    }

    public CaptureTarget Kind { get; }

    /// <summary>Shown in the island while recording ("Pantalla 1", window title...).</summary>
    public string DisplayName { get; }
}

/// <summary>Everything the recorder needs besides the source.</summary>
public sealed record RecordingOptions(
    string OutputPath,
    CaptureAudio Audio,
    int FrameRate,
    RecordingQuality Quality,
    bool ShowCursor,
    string? MicrophoneId);

public sealed record RecordingResult(string Path, TimeSpan Duration, int Width, int Height);

/// <summary>Captures a source to an MP4 file. Implemented by the platform layer.</summary>
public interface IScreenCaptureProvider
{
    /// <summary>Starts capturing. Throws when the source or the encoder cannot be used.</summary>
    Task StartAsync(CaptureSource source, RecordingOptions options, CancellationToken cancellationToken = default);

    void Pause();

    void Resume();

    /// <summary>Stops and finalizes the file.</summary>
    Task<RecordingResult> StopAsync();

    /// <summary>Peak microphone level of the last ~100 ms (0–1); 0 when the microphone is not recorded.</summary>
    double MicrophoneLevel { get; }

    /// <summary>True when microphone audio is actually being captured.</summary>
    bool HasMicrophone { get; }

    /// <summary>Non-fatal problems found while starting (e.g. "microphone unavailable"), already localized.</summary>
    IReadOnlyList<string> Warnings { get; }

    /// <summary>The capture ended on its own (window closed, device lost). The module then stops and saves.</summary>
    event EventHandler<string>? Interrupted;
}

/// <summary>File-system operations the recording module needs (abstracted for tests).</summary>
public interface IRecordingFileSystem
{
    bool FileExists(string path);

    void EnsureFolder(string folder);

    /// <summary>Free bytes on the volume of <paramref name="folder"/>; null when unknown.</summary>
    long? FreeSpace(string folder);

    long SizeOf(string path);

    /// <summary>Moves the file to the Recycle Bin.</summary>
    void Recycle(string path);

    void Move(string from, string to);
}
