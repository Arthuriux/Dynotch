using System.Globalization;

namespace Dynotch.Core.Recording;

/// <summary>Naming and encoding parameters of recordings. Pure functions.</summary>
public static class RecordingFiles
{
    public const string Extension = ".mp4";

    /// <summary>Largest output H.264 encoders accept everywhere; larger captures are scaled down by the encoder.</summary>
    public const int MaxWidth = 3840, MaxHeight = 2160;

    /// <summary>Do not start with less free space than this.</summary>
    public const long MinimumFreeSpace = 500L * 1024 * 1024;

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>"Dynotch 2026-11-30 14.05.22" (dots: colons are not allowed in file names).</summary>
    public static string DefaultBaseName(DateTimeOffset localTime) =>
        "Dynotch " + localTime.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);

    /// <summary>Full path that does not exist yet: "name.mp4", "name (2).mp4"...</summary>
    public static string UniquePath(string folder, string baseName, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        var path = Path.Combine(folder, baseName + Extension);
        for (var i = 2; exists(path) && i < 10_000; i++)
        {
            path = Path.Combine(folder, $"{baseName} ({i}){Extension}");
        }

        return path;
    }

    /// <summary>
    /// Validates a new name typed by the user (without extension). Returns the cleaned name or null when it cannot be
    /// used as a file name.
    /// </summary>
    public static string? CleanName(string? name)
    {
        var n = name?.Trim() ?? string.Empty;
        if (n.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
        {
            n = n[..^Extension.Length].TrimEnd();
        }

        n = n.TrimEnd('.', ' ');
        if (n.Length is 0 or > 200
            || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || n.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) >= 0
            || ReservedNames.Contains(n.Split('.')[0]))
        {
            return null;
        }

        return n;
    }

    /// <summary>Even dimensions (required by H.264/4:2:0), at least 2 px.</summary>
    public static (int Width, int Height) EvenSize(int width, int height) =>
        (Math.Max(2, width & ~1), Math.Max(2, height & ~1));

    /// <summary>Output size: the capture size, scaled down (keeping the aspect ratio) to fit 3840×2160.</summary>
    public static (int Width, int Height) OutputSize(int width, int height)
    {
        width = Math.Max(2, width);
        height = Math.Max(2, height);
        var scale = Math.Min(1.0, Math.Min((double)MaxWidth / width, (double)MaxHeight / height));
        return EvenSize((int)Math.Round(width * scale), (int)Math.Round(height * scale));
    }

    /// <summary>Video bitrate in bits per second for the given output.</summary>
    public static uint VideoBitrate(int width, int height, int frameRate, RecordingQuality quality)
    {
        var bitsPerPixel = quality switch
        {
            RecordingQuality.Standard => 0.06,
            RecordingQuality.Maximum => 0.18,
            _ => 0.10,
        };
        var bps = (double)width * height * Math.Clamp(frameRate, 1, 120) * bitsPerPixel;
        return (uint)Math.Clamp(bps, 1_500_000, 80_000_000);
    }

    public static int NormalizeFrameRate(int fps) => fps >= 45 ? 60 : 30;
}
