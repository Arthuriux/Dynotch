using System.Diagnostics;
using System.Globalization;
using Dynotch.App.Platform;
using Dynotch.Core.Localization;
using Dynotch.Core.Music;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using WinRT.Interop;

namespace Dynotch.App.Music;

/// <summary>Identified songs (spec §10): song, artist, album, cover, service, links, and the history.</summary>
internal sealed class SongsWindow : Window
{
    private readonly SongRecognitionModule _module;
    private readonly Grid _root = new();
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly Button _identify;
    private readonly Button _clear;

    public SongsWindow(SongRecognitionModule module)
    {
        _module = module;
        Title = Loc.Get("Music_WindowTitle");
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
        AppWindow.Resize(new SizeInt32((int)(680 * scale), (int)(640 * scale)));

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var header = new Grid { Padding = new Thickness(28, 22, 28, 12), ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock { Text = Loc.Get("Music_WindowTitle"), Style = (Style)Application.Current.Resources["TitleTextBlockStyle"] });
        _identify = new Button { Content = Loc.Get("Music_Identify"), Style = (Style)Application.Current.Resources["AccentButtonStyle"], VerticalAlignment = VerticalAlignment.Center };
        _identify.Click += async (_, _) =>
        {
            _identify.IsEnabled = false;
            try
            {
                await _module.IdentifyAsync();
            }
            finally
            {
                _identify.IsEnabled = true;
            }
        };
        Grid.SetColumn(_identify, 1);
        header.Children.Add(_identify);
        _clear = new Button { Content = Loc.Get("Music_ClearHistory"), VerticalAlignment = VerticalAlignment.Center };
        _clear.Click += async (_, _) => await ConfirmClearAsync();
        Grid.SetColumn(_clear, 2);
        header.Children.Add(_clear);
        _root.Children.Add(header);

        var scroll = new ScrollViewer { Content = _list, Padding = new Thickness(28, 0, 28, 24) };
        Grid.SetRow(scroll, 1);
        _root.Children.Add(scroll);
        Content = _root;

        _module.HistoryChanged += OnChanged;
        Closed += (_, _) => _module.HistoryChanged -= OnChanged;
        Refresh();
    }

    private void OnChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        _list.Children.Clear();
        var songs = _module.History.ToList();
        if (_module.Last is { } last && songs.All(s => s.Id != last.Id))
        {
            songs.Insert(0, last); // history off: still show the latest result
        }

        _clear.IsEnabled = _module.History.Count > 0;
        if (songs.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = Loc.Get(_module.ActiveProvider is null ? "Music_EmptyNoProvider" : "Music_Empty"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 24, 0, 0),
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
            return;
        }

        for (var i = 0; i < songs.Count; i++)
        {
            _list.Children.Add(Row(songs[i], large: i == 0));
        }
    }

    private Border Row(RecognizedSong song, bool large)
    {
        var size = large ? 120 : 64;
        var grid = new Grid { ColumnSpacing = 14 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var cover = new Grid();
        cover.Children.Add(new FontIcon { Glyph = "", FontSize = large ? 34 : 20, Opacity = 0.5 });
        if (SongLinks.IsHttps(song.ArtworkUrl))
        {
            // The cover is loaded from the online service that identified the song (already an online feature).
            cover.Children.Add(new Image { Source = new BitmapImage(new Uri(song.ArtworkUrl!)), Stretch = Stretch.UniformToFill });
        }

        grid.Children.Add(new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(8),
            Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
            Child = cover,
        });

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = song.Title,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Style = (Style)Application.Current.Resources[large ? "SubtitleTextBlockStyle" : "BodyStrongTextBlockStyle"],
            IsTextSelectionEnabled = true,
        });
        text.Children.Add(new TextBlock { Text = song.Artist, TextTrimming = TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = true });
        var details = string.IsNullOrEmpty(song.Album) ? string.Empty : song.Album + " · ";
        details += $"{song.Service} · {song.RecognizedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}";
        text.Children.Add(new TextBlock
        {
            Text = details,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(LinkButton("Spotify", SongLinks.For(song, SongLinks.Spotify)));
        actions.Children.Add(LinkButton("YouTube", SongLinks.For(song, SongLinks.YouTube)));
        actions.Children.Add(LinkButton("Apple Music", SongLinks.For(song, SongLinks.AppleMusic)));
        actions.Children.Add(IconButton("", "Music_CopyInfo", () =>
        {
            var package = new DataPackage();
            package.SetText(song.Summary);
            Clipboard.SetContent(package);
        }));
        if (_module.History.Any(s => s.Id == song.Id))
        {
            actions.Children.Add(IconButton("", "Music_Delete", () => _ = _module.DeleteAsync(song.Id)));
        }

        text.Children.Add(actions);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        return new Border
        {
            Child = grid,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
        };
    }

    private static Button LinkButton(string text, string url)
    {
        var b = new Button { Content = text, FontSize = 12, Padding = new Thickness(10, 4, 10, 4) };
        ToolTipService.SetToolTip(b, url);
        b.Click += (_, _) =>
        {
            if (SongLinks.IsHttps(url))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    App.LogUnexpected(ex, "Open song link");
                }
            }
        };
        return b;
    }

    private static Button IconButton(string glyph, string key, Action onClick)
    {
        var b = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 14 },
            Width = 34,
            Height = 30,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        var label = Loc.Get(key);
        AutomationProperties.SetName(b, label);
        ToolTipService.SetToolTip(b, label);
        b.Click += (_, _) => onClick();
        return b;
    }

    private async Task ConfirmClearAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = _root.XamlRoot,
            Title = Loc.Get("Music_ClearHistory"),
            Content = Loc.Get("Music_ClearConfirm"),
            PrimaryButtonText = Loc.Get("Music_ClearHistory"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await _module.ClearAsync();
        }
    }
}
