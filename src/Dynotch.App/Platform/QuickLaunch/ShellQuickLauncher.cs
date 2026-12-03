using System.Diagnostics;
using Dynotch.Core.Productivity;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Dynotch.App.Platform.QuickLaunch;

/// <summary>Opens quick-launch items with the Windows shell, as a double-click in Explorer would.</summary>
internal sealed class ShellQuickLauncher(ILogger<ShellQuickLauncher> logger) : IQuickLauncher
{
    public bool Launch(QuickLaunchItem item)
    {
        var target = item.Target.Trim();
        switch (item.Kind)
        {
            case QuickLaunchKind.Folder when !Directory.Exists(target):
            case QuickLaunchKind.App or QuickLaunchKind.File when !File.Exists(target):
                logger.LogInformation("Quick launch target is missing.");
                return false;
        }

        var info = new ProcessStartInfo(target) { UseShellExecute = true };
        if (item.Kind == QuickLaunchKind.App)
        {
            info.Arguments = item.Arguments;
            info.WorkingDirectory = Path.GetDirectoryName(target) ?? string.Empty;
        }

        try
        {
            using var _ = Process.Start(info);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            logger.LogWarning(ex, "Quick launch: Windows could not open the {Kind}.", item.Kind);
            return false;
        }
    }
}

/// <summary>Icons of quick-launch items: the user's image, or the shell's icon for the app, file or folder.</summary>
internal static class QuickLaunchIcons
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when there is no icon (URLs without an image, missing targets): the caller shows a glyph.</summary>
    public static async Task<ImageSource?> LoadAsync(QuickLaunchItem item, uint size = 32)
    {
        var key = $"{item.IconPath}|{item.Target}|{size}";
        if (Cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        ImageSource? image = null;
        try
        {
            if (item.IconPath is { } icon && File.Exists(icon))
            {
                image = new BitmapImage(new Uri(icon)) { DecodePixelWidth = (int)size * 2 };
            }
            else if (item.Kind != QuickLaunchKind.Url)
            {
                StorageItemThumbnail? thumbnail = item.Kind == QuickLaunchKind.Folder
                    ? Directory.Exists(item.Target) ? await (await StorageFolder.GetFolderFromPathAsync(item.Target)).GetThumbnailAsync(ThumbnailMode.SingleItem, size) : null
                    : File.Exists(item.Target) ? await (await StorageFile.GetFileFromPathAsync(item.Target)).GetThumbnailAsync(ThumbnailMode.SingleItem, size) : null;
                if (thumbnail is not null)
                {
                    using (thumbnail)
                    {
                        var bitmap = new BitmapImage();
                        await bitmap.SetSourceAsync(thumbnail);
                        image = bitmap;
                    }
                }
            }
        }
        catch (Exception)
        {
            image = null; // no icon: a glyph is shown
        }

        Cache[key] = image;
        return image;
    }

    public static string GlyphFor(QuickLaunchKind kind) => kind switch
    {
        QuickLaunchKind.Url => "",
        QuickLaunchKind.Folder => "",
        QuickLaunchKind.File => "",
        _ => "",
    };
}
