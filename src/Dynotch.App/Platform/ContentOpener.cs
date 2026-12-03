using System.Diagnostics;
using Dynotch.Core.Clipboard;

namespace Dynotch.App.Platform;

/// <summary>
/// Opens clipboard entries safely: only http(s) links are launched; copied files are revealed in Explorer (never
/// executed); images open with the default viewer.
/// </summary>
internal static class ContentOpener
{
    public static void Open(ClipboardEntry entry)
    {
        try
        {
            switch (entry.Kind)
            {
                case ClipboardItemKind.Link when Uri.TryCreate(entry.Text?.Trim(), UriKind.Absolute, out var uri)
                                                 && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps):
                    Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                    break;
                case ClipboardItemKind.Image when entry.ImagePath is { } image && File.Exists(image):
                    Process.Start(new ProcessStartInfo(image) { UseShellExecute = true });
                    break;
                case ClipboardItemKind.Files:
                    var path = entry.FilePaths?.FirstOrDefault(p => File.Exists(p) || Directory.Exists(p));
                    if (path is not null)
                    {
                        FileOpener.Reveal(path);
                    }

                    break;
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Open clipboard entry");
        }
    }
}
