using Dynotch.Core.Clipboard;

namespace Dynotch.Infrastructure.Persistence;

/// <summary>Saves clipboard images as PNG files in a private local folder.</summary>
public sealed class FileClipboardImageStore(string folder) : IClipboardImageStore
{
    public async Task<string> SaveAsync(string id, byte[] png, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(png);
        if (id.Any(c => !char.IsAsciiLetterOrDigit(c)))
        {
            throw new ArgumentException("Invalid id.", nameof(id)); // never build paths from arbitrary input
        }

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, id + ".png");
        await File.WriteAllBytesAsync(path, png, cancellationToken).ConfigureAwait(false);
        return path;
    }

    public void Delete(string? path)
    {
        if (string.IsNullOrEmpty(path) || !IsInside(path))
        {
            return; // only ever delete our own files
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void DeleteAllExcept(IReadOnlySet<string> keep)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*.png"))
        {
            if (!keep.Contains(file))
            {
                Delete(file);
            }
        }
    }

    private bool IsInside(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
