using Dynotch.Core.Abstractions;
using System.Security.Cryptography;
using System.Text;

namespace Dynotch.Core.Clipboard;

public enum ClipboardItemKind { Text, Link, Image, Files }

public enum ClipboardFilter { All, Text, Links, Images, Files }

/// <summary>An item of the clipboard history.</summary>
/// <param name="Hash">Content hash used to detect duplicates.</param>
/// <param name="ImagePath">Local PNG file for image entries.</param>
public sealed record ClipboardEntry(
    string Id,
    ClipboardItemKind Kind,
    DateTimeOffset CapturedAt,
    string Hash,
    string? Text,
    IReadOnlyList<string>? FilePaths,
    string? ImagePath,
    int ImageWidth,
    int ImageHeight,
    bool IsPinned)
{
    /// <summary>One-line preview (no line breaks), at most <paramref name="max"/> characters.</summary>
    public string Preview(int max = 120)
    {
        var raw = Kind switch
        {
            ClipboardItemKind.Files => string.Join(", ", (FilePaths ?? []).Select(Path.GetFileName)),
            ClipboardItemKind.Image => $"{ImageWidth}×{ImageHeight}",
            _ => Text ?? string.Empty,
        };

        var oneLine = string.Join(' ', raw.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return oneLine.Length <= max ? oneLine : oneLine[..(max - 1)] + "…";
    }

    public bool Matches(ClipboardFilter filter) => filter switch
    {
        ClipboardFilter.Text => Kind == ClipboardItemKind.Text,
        ClipboardFilter.Links => Kind == ClipboardItemKind.Link,
        ClipboardFilter.Images => Kind == ClipboardItemKind.Image,
        ClipboardFilter.Files => Kind == ClipboardItemKind.Files,
        _ => true,
    };

    public bool Matches(string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return true;
        }

        var s = search.Trim();
        return (Text?.Contains(s, StringComparison.CurrentCultureIgnoreCase) ?? false)
               || (FilePaths?.Any(p => p.Contains(s, StringComparison.CurrentCultureIgnoreCase)) ?? false);
    }
}

/// <summary>Turns raw captures into history entries.</summary>
public static class ClipboardClassifier
{
    /// <summary>Text longer than this is not captured (keeps memory and the database small).</summary>
    public const int MaxTextLength = 1_000_000;

    /// <summary>Returns null when the capture should not be stored (empty, too large…).</summary>
    public static ClipboardEntry? Create(ClipboardCapture capture, string id, DateTimeOffset now, string? imagePath = null)
    {
        ArgumentNullException.ThrowIfNull(capture);
        switch (capture.Kind)
        {
            case ClipboardItemKind.Text:
            case ClipboardItemKind.Link:
            {
                var text = capture.Text;
                if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength)
                {
                    return null;
                }

                var kind = IsLink(text) ? ClipboardItemKind.Link : ClipboardItemKind.Text;
                return new ClipboardEntry(id, kind, now, Hash("t:" + text), text, null, null, 0, 0, false);
            }

            case ClipboardItemKind.Files:
            {
                var files = capture.FilePaths?.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray() ?? [];
                return files.Length == 0
                    ? null
                    : new ClipboardEntry(id, ClipboardItemKind.Files, now, Hash("f:" + string.Join('|', files)), null, files, null, 0, 0, false);
            }

            case ClipboardItemKind.Image:
                return capture.ImagePng is not { Length: > 0 } png
                    ? null
                    : new ClipboardEntry(id, ClipboardItemKind.Image, now, Hash(png), null, null, imagePath,
                        capture.ImageWidth, capture.ImageHeight, false);

            default:
                return null;
        }
    }

    /// <summary>A single absolute http(s) URL (surrounding whitespace allowed).</summary>
    public static bool IsLink(string text)
    {
        var t = text.Trim();
        return t.Length <= 4096
               && !t.Any(char.IsWhiteSpace)
               && Uri.TryCreate(t, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    public static string Hash(string value) => Hash(Encoding.UTF8.GetBytes(value));

    public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data))[..32];
}
