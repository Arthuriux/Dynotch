using Dynotch.Core.Clipboard;

namespace Dynotch.Core.Abstractions;

/// <summary>Raw content read from the system clipboard.</summary>
/// <param name="ImagePng">PNG-encoded image (images are normalized to PNG by the provider).</param>
public sealed record ClipboardCapture(
    ClipboardItemKind Kind,
    string? Text,
    IReadOnlyList<string>? FilePaths,
    byte[]? ImagePng,
    int ImageWidth,
    int ImageHeight);

/// <summary>
/// System clipboard access. Implementations must skip content marked as sensitive by its source
/// (Windows: ExcludeClipboardContentFromMonitorProcessing / CanIncludeInClipboardHistory = 0).
/// Content never leaves the PC (spec §12, §43).
/// </summary>
public interface IClipboardProvider : IAsyncDisposable
{
    /// <summary>New clipboard content (may be raised on any thread).</summary>
    event EventHandler<ClipboardCapture>? Captured;

    Task StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>Puts an entry back on the clipboard.</summary>
    Task<bool> SetAsync(ClipboardEntry entry, CancellationToken cancellationToken = default);
}
