namespace Dynotch.Core.Clipboard;

/// <summary>Persistence of clipboard entries (SQLite in production).</summary>
public interface IClipboardStore
{
    Task<IReadOnlyList<ClipboardEntry>> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Replaces the stored set with <paramref name="entries"/>.</summary>
    Task ReplaceAllAsync(IReadOnlyList<ClipboardEntry> entries, CancellationToken cancellationToken = default);
}

/// <summary>Storage of clipboard images as local PNG files.</summary>
public interface IClipboardImageStore
{
    Task<string> SaveAsync(string id, byte[] png, CancellationToken cancellationToken = default);

    void Delete(string? path);

    /// <summary>Deletes every stored image not in <paramref name="keep"/> (orphans after a crash).</summary>
    void DeleteAllExcept(IReadOnlySet<string> keep);
}
