using System.Security.Cryptography;
using System.Text;

namespace Dynotch.Core.Transfer;

/// <summary>A file the PC offers to the phone.</summary>
public sealed record OfferedFile(string Id, string Path, string Name, long SizeBytes);

/// <summary>A file the phone wants to send (waits for the user's confirmation).</summary>
public sealed record IncomingFile(string Id, string FileName, long SizeBytes, string FromAddress);

public enum TransferDirection
{
    Received,
    Sent,
}

/// <summary>A finished transfer shown in the session window.</summary>
public sealed record TransferRecord(TransferDirection Direction, string Name, long SizeBytes, string? SavedPath, DateTimeOffset At);

/// <summary>Security and naming helpers for LAN transfers. Pure functions.</summary>
public static class TransferSecurity
{
    /// <summary>URL-safe random token with 128 bits of entropy.</summary>
    public static string NewToken() => Base64Url(RandomNumberGenerator.GetBytes(16));

    /// <summary>Six random digits (typed on the phone when the QR code cannot be scanned).</summary>
    public static string NewCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    public static bool FixedTimeEquals(string? a, string? b) =>
        a is not null && b is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    /// <summary>
    /// A safe file name from what the phone sent: no folders, no reserved names, no control or invalid characters,
    /// no leading dots, at most 150 characters. Never empty.
    /// </summary>
    public static string SafeFileName(string? name)
    {
        var n = (name ?? string.Empty).Replace('\\', '/');
        n = n[(n.LastIndexOf('/') + 1)..];
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '|', '?', '*']).ToHashSet();
        var sb = new StringBuilder(n.Length);
        foreach (var c in n)
        {
            sb.Append(char.IsControl(c) || invalid.Contains(c) ? '_' : c);
        }

        n = sb.ToString().Trim().TrimStart('.').TrimEnd('.', ' ');
        if (n.Length == 0)
        {
            n = "archivo";
        }

        var ext = Path.GetExtension(n);
        var stem = Path.GetFileNameWithoutExtension(n);
        if (IsReserved(stem))
        {
            stem = "_" + stem;
        }

        if (ext.Length > 20)
        {
            ext = string.Empty;
        }

        if (stem.Length + ext.Length > 150)
        {
            stem = stem[..Math.Max(1, 150 - ext.Length)];
        }

        return stem + ext;
    }

    /// <summary>Path in <paramref name="folder"/> that does not exist yet ("a.jpg", "a (2).jpg"...).</summary>
    public static string UniquePath(string folder, string fileName, Func<string, bool> exists)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var path = Path.Combine(folder, fileName);
        for (var i = 2; exists(path) && i < 10_000; i++)
        {
            path = Path.Combine(folder, $"{stem} ({i}){ext}");
        }

        return path;
    }

    private static bool IsReserved(string stem)
    {
        var s = stem.Split('.')[0].ToUpperInvariant();
        return s is "CON" or "PRN" or "AUX" or "NUL"
               || (s.Length == 4 && (s.StartsWith("COM", StringComparison.Ordinal) || s.StartsWith("LPT", StringComparison.Ordinal)) && char.IsAsciiDigit(s[3]));
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Formats sizes for the UI ("8,4 MB").</summary>
public static class ByteSize
{
    public static string Format(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes} B",
    };
}
