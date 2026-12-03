using System.Globalization;
using Dynotch.App.Platform;
using Dynotch.Core.FileTray;
using Dynotch.Core.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Dynotch.App.Island;

/// <summary>File tray: the island as a drop target and the panel's tray view.</summary>
public sealed partial class IslandWindow
{
    private const int MaxFileRows = 100;

    private FileTrayModule? _files;
    private bool _dragActive;
    private readonly Dictionary<string, BitmapImage> _shellIcons = new(StringComparer.OrdinalIgnoreCase);

    private void InitializeFiles(FileTrayModule module)
    {
        _files = module;
        module.Tray.Changed += (_, _) => _dispatcher.TryEnqueue(() =>
        {
            if (_panelView == PanelPage.Files)
            {
                RefreshFilesList();
            }
        });

        DragAllBar.DragStarting += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var items = await ToStorageItemsAsync(_files?.Tray.Items ?? []);
                if (items.Count == 0)
                {
                    args.Cancel = true;
                    return;
                }

                args.AllowedOperations = DataPackageOperation.Copy;
                args.Data.RequestedOperation = DataPackageOperation.Copy;
                args.Data.SetStorageItems(items);
            }
            finally
            {
                deferral.Complete();
            }
        };
    }

    // ------------------------------------------------------------------ drop target

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (!CanAcceptDrop(e))
        {
            return;
        }

        e.AcceptedOperation = DataPackageOperation.Copy;
        if (!_dragActive)
        {
            _dragActive = true;
            _interaction.DragEntered();
            UpdateDropOverlay();
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!CanAcceptDrop(e))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = Loc.Get("Shelf_DropHere");
        e.DragUIOverride.IsGlyphVisible = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        // Leave also bubbles when moving between child elements: only end when the cursor really left the island.
        if (_dragActive && !IsCursorOverIsland())
        {
            EndDrag();
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            if (CanAcceptDrop(e) && _files is not null)
            {
                var items = await e.DataView.GetStorageItemsAsync();
                _files.AddPaths(items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)));
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Drop failed.");
        }
        finally
        {
            deferral.Complete();
            EndDrag();
        }
    }

    private bool CanAcceptDrop(DragEventArgs e) =>
        _files is { AcceptsDrops: true } && e.DataView.Contains(StandardDataFormats.StorageItems);

    private void EndDrag()
    {
        _dragActive = false;
        UpdateDropOverlay();
        _interaction.DragExited();
    }

    private void UpdateDropOverlay()
    {
        var v = _dragActive ? Visibility.Visible : Visibility.Collapsed;
        ExpandedDrop.Visibility = v;
        PanelDrop.Visibility = v;
    }

    // ------------------------------------------------------------------ tray list

    private void RefreshFilesList()
    {
        FilesList.Children.Clear();
        var items = _files?.Tray.Items ?? [];

        DragAllBar.Visibility = items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        DragAllText.Text = Loc.Format("Shelf_DragAll", items.Count);
        AutomationProperties.SetName(DragAllBar, DragAllText.Text);

        if (items.Count == 0)
        {
            FilesList.Children.Add(new TextBlock
            {
                Text = Loc.Get("Shelf_Empty"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 8, 0, 0),
                Foreground = (Brush)Root.Resources["IslandSecondaryText"],
            });
            return;
        }

        foreach (var item in items.Take(MaxFileRows))
        {
            FilesList.Children.Add(BuildFileRow(item));
        }
    }

    private Grid BuildFileRow(TrayItem item)
    {
        var row = new Grid
        {
            ColumnSpacing = 8,
            Padding = new Thickness(4, 3, 0, 3),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            CanDrag = true,
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Real shell icon (or thumbnail for images), with a glyph until it loads.
        var icon = new Image { Width = 28, Height = 28, Stretch = Stretch.Uniform };
        var glyph = new TextBlock
        {
            Text = item.IsFolder ? "" : "",
            FontFamily = (FontFamily)Root.Resources["IconFont"],
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        };
        var iconHost = new Grid { Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Center, Children = { glyph, icon } };
        _ = LoadShellIconAsync(item, icon, glyph);
        row.Children.Add(iconHost);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        });
        var folder = Path.GetFileName(Path.GetDirectoryName(item.Path) ?? string.Empty);
        text.Children.Add(new TextBlock
        {
            Text = item.IsFolder ? $"{Loc.Get("Shelf_Folder")} · {folder}" : $"{FormatSize(item.Size)} · {folder}",
            FontSize = 10.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(ActionButton("", "Shelf_Reveal", () => FileOpener.Reveal(item.Path)));
        actions.Children.Add(ActionButton("", "Shelf_Remove", () => _files?.Remove(item.Path)));
        Grid.SetColumn(actions, 2);
        row.Children.Add(actions);

        AutomationProperties.SetName(row, $"{Loc.Get("Shelf_Open")}: {item.Name}");
        row.DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            FileOpener.Open(item.Path);
        };
        row.Tapped += (_, e) => e.Handled = true; // single tap must not toggle the panel
        row.PointerEntered += (_, _) => row.Background = (Brush)Root.Resources["IslandHoverBrush"];
        row.PointerExited += (_, _) => row.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        // Drag the file out to any app (Explorer, Discord, Photoshop, Paint, browser…).
        row.DragStarting += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var items = await ToStorageItemsAsync([item]);
                if (items.Count == 0)
                {
                    args.Cancel = true;
                    _files?.RemoveMissing();
                    return;
                }

                args.AllowedOperations = DataPackageOperation.Copy;
                args.Data.RequestedOperation = DataPackageOperation.Copy;
                args.Data.SetStorageItems(items);
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Tray drag failed.");
                args.Cancel = true;
            }
            finally
            {
                deferral.Complete();
            }
        };

        return row;
    }

    private async Task LoadShellIconAsync(TrayItem item, Image target, TextBlock fallback)
    {
        try
        {
            if (!_shellIcons.TryGetValue(item.Path, out var bitmap))
            {
                IStorageItemProperties storage = item.IsFolder
                    ? await StorageFolder.GetFolderFromPathAsync(item.Path)
                    : await StorageFile.GetFileFromPathAsync(item.Path);
                using var thumb = await storage.GetThumbnailAsync(ThumbnailMode.ListView, 48, ThumbnailOptions.UseCurrentScale);
                if (thumb is null)
                {
                    return;
                }

                bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(thumb);
                _shellIcons[item.Path] = bitmap;
            }

            target.Source = bitmap;
            fallback.Visibility = Visibility.Collapsed;
        }
        catch (Exception)
        {
            // Missing file or no thumbnail: keep the glyph.
        }
    }

    private static async Task<List<IStorageItem>> ToStorageItemsAsync(IEnumerable<TrayItem> items)
    {
        var list = new List<IStorageItem>();
        foreach (var item in items)
        {
            try
            {
                if (item.IsFolder && Directory.Exists(item.Path))
                {
                    list.Add(await StorageFolder.GetFolderFromPathAsync(item.Path));
                }
                else if (!item.IsFolder && File.Exists(item.Path))
                {
                    list.Add(await StorageFile.GetFileFromPathAsync(item.Path));
                }
            }
            catch (Exception)
            {
                // Inaccessible: skip it.
            }
        }

        return list;
    }

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : value.ToString(value < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " " + units[unit];
    }
}
