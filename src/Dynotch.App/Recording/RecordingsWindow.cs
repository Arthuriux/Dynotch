using System.Globalization;
using Dynotch.App.Platform;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Recording;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.FileProperties;
using WinRT.Interop;

namespace Dynotch.App.Recording;

/// <summary>Library of recordings (spec §14): play, open location, rename and delete.</summary>
internal sealed class RecordingsWindow : Window
{
    private readonly RecordingLibrary _library;
    private readonly RecordingModule _module;
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly TextBlock _summary = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _root = new();
    private readonly Dictionary<string, BitmapImage> _thumbnails = new(StringComparer.OrdinalIgnoreCase);

    public RecordingsWindow(RecordingLibrary library, RecordingModule module)
    {
        _library = library;
        _module = module;
        Title = Loc.Get("Rec_LibraryTitle");

        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
        }
        else
        {
            _root.Background = (Brush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"];
        }

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Dynotch.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        var scale = Native.GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new SizeInt32((int)(760 * scale), (int)(640 * scale)));

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Padding = new Thickness(28, 22, 28, 10), ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { Spacing = 2 };
        titles.Children.Add(new TextBlock { Text = Loc.Get("Rec_LibraryTitle"), Style = (Style)Application.Current.Resources["TitleTextBlockStyle"] });
        _summary.Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
        _summary.Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        titles.Children.Add(_summary);
        header.Children.Add(titles);
        var openFolder = new Button { Content = Loc.Get("Rec_OpenFolder"), VerticalAlignment = VerticalAlignment.Center };
        openFolder.Click += (_, _) => OpenFolder();
        Grid.SetColumn(openFolder, 1);
        header.Children.Add(openFolder);
        _root.Children.Add(header);

        var scroll = new ScrollViewer { Content = _list, Padding = new Thickness(28, 0, 28, 24) };
        Grid.SetRow(scroll, 1);
        _root.Children.Add(scroll);
        Content = _root;

        _library.Changed += OnLibraryChanged;
        Closed += (_, _) => _library.Changed -= OnLibraryChanged;
        Refresh();
    }

    private void OnLibraryChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Refresh);

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_module.OutputFolder);
            FileOpener.Open(_module.OutputFolder);
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Open recordings folder");
        }
    }

    private void Refresh()
    {
        var items = _library.Items;
        _list.Children.Clear();
        var totalBytes = items.Sum(i => i.SizeBytes);
        _summary.Text = items.Count == 0
            ? _module.OutputFolder
            : Loc.Format("Rec_LibrarySummary", items.Count, FormatBytes(totalBytes), _module.OutputFolder);

        if (items.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = Loc.Get("Rec_LibraryEmpty"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 24, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
            return;
        }

        foreach (var entry in items)
        {
            _list.Children.Add(Row(entry));
        }
    }

    private Border Row(RecordingEntry entry)
    {
        var grid = new Grid { ColumnSpacing = 14 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var image = new Image { Stretch = Stretch.UniformToFill };
        var thumb = new Border
        {
            Width = 128,
            Height = 72,
            CornerRadius = new CornerRadius(6),
            Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
            Child = new Grid
            {
                Children =
                {
                    new FontIcon { Glyph = "", FontSize = 20, Opacity = 0.5 },
                    image,
                },
            },
        };
        _ = LoadThumbnailAsync(entry.Path, image);
        grid.Children.Add(thumb);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(new TextBlock { Text = entry.Name, TextTrimming = TextTrimming.CharacterEllipsis, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        var details = $"{entry.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)} · {DurationFormatter.Format(entry.Duration)} · {FormatBytes(entry.SizeBytes)}";
        if (entry.Width > 0)
        {
            details += $" · {entry.Width}×{entry.Height}";
        }

        text.Children.Add(new TextBlock
        {
            Text = details,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(IconButton("", "Rec_Play", () => FileOpener.Open(entry.Path)));
        actions.Children.Add(IconButton("", "Rec_ShowInFolder", () => FileOpener.Reveal(entry.Path)));
        actions.Children.Add(IconButton("", "Rec_Rename", () => _ = RenameAsync(entry)));
        actions.Children.Add(IconButton("", "Rec_Delete", () => _ = DeleteAsync(entry)));
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        return new Border
        {
            Child = grid,
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
        };
    }

    private static Button IconButton(string glyph, string key, Action onClick)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 15 },
            Width = 38,
            Height = 34,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        var label = Loc.Get(key);
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
        button.Click += (_, _) =>
        {
            try
            {
                onClick();
            }
            catch (Exception ex)
            {
                App.LogUnexpected(ex, $"Recording action {key}");
            }
        };
        return button;
    }

    private async Task LoadThumbnailAsync(string path, Image target)
    {
        try
        {
            if (!_thumbnails.TryGetValue(path, out var bitmap))
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.VideosView, 256, ThumbnailOptions.UseCurrentScale);
                if (thumbnail is null)
                {
                    return;
                }

                bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(thumbnail);
                _thumbnails[path] = bitmap;
            }

            target.Source = bitmap;
        }
        catch (Exception ex)
        {
            App.LogTrace($"No thumbnail for a recording: {ex.Message}");
        }
    }

    private async Task RenameAsync(RecordingEntry entry)
    {
        var box = new TextBox { Text = entry.Name, MinWidth = 360 };
        var error = new TextBlock
        {
            Text = Loc.Get("Rec_RenameInvalid"),
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap,
        };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(box);
        panel.Children.Add(error);
        var dialog = new ContentDialog
        {
            XamlRoot = _root.XamlRoot,
            Title = Loc.Get("Rec_Rename"),
            Content = panel,
            PrimaryButtonText = Loc.Get("Rec_Rename"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        box.Loaded += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                RecordingEntry? renamed = null;
                try
                {
                    renamed = await _library.RenameAsync(entry, box.Text);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    App.LogWarning($"Rename failed: {ex.Message}");
                }

                if (renamed is null)
                {
                    error.Visibility = Visibility.Visible;
                    args.Cancel = true;
                }
                else
                {
                    _thumbnails.Remove(entry.Path);
                }
            }
            finally
            {
                deferral.Complete();
            }
        };
        await dialog.ShowAsync();
    }

    private async Task DeleteAsync(RecordingEntry entry)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = _root.XamlRoot,
            Title = Loc.Get("Rec_Delete"),
            Content = Loc.Format("Rec_DeleteConfirm", entry.Name),
            PrimaryButtonText = Loc.Get("Rec_Delete"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            await _library.DeleteAsync(entry);
            _thumbnails.Remove(entry.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            App.LogWarning($"Delete failed: {ex.Message}");
            await new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = Loc.Get("Rec_Delete"),
                Content = Loc.Get("Rec_DeleteFailed"),
                CloseButtonText = Loc.Get("Common_Ok"),
            }.ShowAsync();
        }
    }

    internal static string FormatBytes(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes} B",
    };
}
