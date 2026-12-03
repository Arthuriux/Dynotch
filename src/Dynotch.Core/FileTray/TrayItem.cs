namespace Dynotch.Core.FileTray;

/// <summary>A file or folder kept in the island's tray (a reference to its original location, not a copy).</summary>
public sealed record TrayItem(string Path, string Name, bool IsFolder, long Size, DateTimeOffset AddedAt);

/// <summary>File-system queries (abstracted for tests).</summary>
public interface IFileProbe
{
    /// <summary>False when the path does not exist (or cannot be accessed).</summary>
    bool TryGetInfo(string path, out bool isFolder, out long size);
}

/// <summary>Persistence of the tray (only used when "keep between sessions" is on).</summary>
public interface IFileTrayStore
{
    Task<IReadOnlyList<(string Path, DateTimeOffset AddedAt)>> LoadAsync(CancellationToken cancellationToken = default);

    Task ReplaceAllAsync(IReadOnlyList<TrayItem> items, CancellationToken cancellationToken = default);
}
