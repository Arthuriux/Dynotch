using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Dynotch.App.Platform;
using Dynotch.Core.Displays;
using Dynotch.Core.Layout;
using Dynotch.Core.Localization;
using Dynotch.Core.ScreenSearch;
using Dynotch.Core.Settings;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;
using WinRT.Interop;

namespace Dynotch.App.ScreenSearch;

/// <summary>
/// Screen search (spec §15): shows a frozen still of the monitor, lets the user select a region and analyzes it
/// locally (OCR, links, QR codes). Results appear in a card next to the selection. Esc closes.
/// </summary>
internal sealed class ScreenSearchWindow : Window
{
    private const double MinSize = 8;
    private const double CardWidth = 380;

    private readonly ScreenImage _image;
    private readonly ScreenSearchAnalyzer _analyzer;
    private readonly SettingsService _settings;
    private readonly string _saveFolder;
    private readonly CrossGrid _root = new() { Background = new SolidColorBrush(Colors.Black) };
    private readonly Canvas _canvas = new();
    private readonly Canvas _highlights = new() { IsHitTestVisible = false };
    private readonly Rectangle[] _shade = new Rectangle[4];
    private readonly Rectangle _frame = new() { Stroke = new SolidColorBrush(Colors.White), StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
    private readonly Border _hint;
    private readonly Border _card = new()
    {
        Width = CardWidth,
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(16, 14, 16, 14),
        Background = new SolidColorBrush(Color.FromArgb(245, 28, 28, 34)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
        BorderThickness = new Thickness(1),
        Visibility = Visibility.Collapsed,
    };

    private readonly ProgressRing _busy = new() { Width = 28, Height = 28, IsActive = false, Visibility = Visibility.Collapsed };
    private WindowSubclass? _subclass;
    private Windows.Foundation.Point? _start;
    private Windows.Foundation.Rect _selection;
    private ScreenImage? _region;
    private ScreenSearchResult? _result;
    private CancellationTokenSource? _analysis;
    private TextBlock? _status;
    private double _scale = 1;

    public ScreenSearchWindow(DisplayInfo display, ScreenImage image, ScreenSearchAnalyzer analyzer, SettingsService settings, string saveFolder)
    {
        _image = image;
        _analyzer = analyzer;
        _settings = settings;
        _saveFolder = saveFolder;
        Title = Loc.Get("Search_Title");

        var hwnd = WindowNative.GetWindowHandle(this);
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
        }

        var style = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE);
        style = (style | Native.WS_POPUP) & ~(Native.WS_CAPTION | Native.WS_THICKFRAME | Native.WS_SYSMENU | Native.WS_MINIMIZEBOX | Native.WS_MAXIMIZEBOX);
        Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, (nint)style);
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (nint)((ex | Native.WS_EX_TOOLWINDOW) & ~Native.WS_EX_APPWINDOW));
        _subclass = new WindowSubclass(hwnd);
        _subclass.MessageReceived += (_, e) =>
        {
            if (e.Message == Native.WM_NCCALCSIZE && e.WParam != 0)
            {
                e.Result = 0;
                e.Handled = true;
            }
        };
        var corner = Native.DWMWCP_DONOTROUND;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        // The frozen screen.
        var bitmap = new WriteableBitmap(image.Width, image.Height);
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(image.Bgra, 0, image.Bgra.Length);
        }

        _root.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Fill });
        for (var i = 0; i < _shade.Length; i++)
        {
            _shade[i] = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)) };
            _canvas.Children.Add(_shade[i]);
        }

        _canvas.Children.Add(_highlights);
        _canvas.Children.Add(_frame);
        _canvas.Children.Add(_busy);
        _canvas.Children.Add(_card);
        _root.Children.Add(_canvas);
        _hint = Hint();
        _root.Children.Add(_hint);
        _root.RequestedTheme = ElementTheme.Dark;
        _root.IsTabStop = true;
        _root.PointerPressed += OnPressed;
        _root.PointerMoved += OnMoved;
        _root.PointerReleased += OnReleased;
        _root.KeyDown += OnKeyDown;
        _root.SizeChanged += (_, _) => Layout();
        _card.PointerPressed += (_, e) => e.Handled = true; // clicks in the card never start a new selection
        _card.PointerReleased += (_, e) => e.Handled = true;
        Content = _root;
        Closed += (_, _) =>
        {
            _analysis?.Cancel();
            _subclass?.Dispose();
        };

        var b = display.Bounds;
        AppWindow.MoveAndResize(new RectInt32(b.X, b.Y, b.Width, b.Height));
        Activate();
        WindowActivation.BringToFront(hwnd);
        _root.Loaded += (_, _) =>
        {
            _scale = _root.XamlRoot?.RasterizationScale ?? 1.0;
            _root.Focus(FocusState.Programmatic);
            Layout();
        };
    }

    private static Border Hint() => new()
    {
        Child = new TextBlock { Text = Loc.Get("Search_Hint"), Foreground = new SolidColorBrush(Colors.White), FontSize = 14 },
        Background = new SolidColorBrush(Color.FromArgb(230, 20, 20, 24)),
        CornerRadius = new CornerRadius(18),
        Padding = new Thickness(18, 9, 18, 9),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, 64, 0, 0),
        IsHitTestVisible = false,
    };

    // ---------------------------------------------------------------- selection

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(_root);
        if (point.Properties.IsRightButtonPressed)
        {
            Close();
            return;
        }

        _analysis?.Cancel();
        _card.Visibility = Visibility.Collapsed;
        _busy.Visibility = Visibility.Collapsed;
        _highlights.Children.Clear();
        _hint.Visibility = Visibility.Collapsed;
        _start = point.Position;
        _selection = new Windows.Foundation.Rect(point.Position, point.Position);
        _root.CapturePointer(e.Pointer);
        Layout();
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_start is not { } start)
        {
            return;
        }

        var p = e.GetCurrentPoint(_root).Position;
        _selection = new Windows.Foundation.Rect(start,
            new Windows.Foundation.Point(Math.Clamp(p.X, 0, _root.ActualWidth), Math.Clamp(p.Y, 0, _root.ActualHeight)));
        Layout();
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_start is null)
        {
            return;
        }

        _start = null;
        _root.ReleasePointerCaptures();
        if (_selection.Width < MinSize || _selection.Height < MinSize)
        {
            _selection = default;
            _hint.Visibility = Visibility.Visible;
            Layout();
            return;
        }

        _region = _image.Crop(ToPixels(_selection));
        if (_region is not null)
        {
            _ = AnalyzeAsync(_region);
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private PixelRect ToPixels(Windows.Foundation.Rect r) => new(
        (int)Math.Round(r.X * _scale), (int)Math.Round(r.Y * _scale),
        (int)Math.Round(r.Width * _scale), (int)Math.Round(r.Height * _scale));

    // ---------------------------------------------------------------- analysis

    private async Task AnalyzeAsync(ScreenImage region)
    {
        _analysis?.Cancel();
        var cts = new CancellationTokenSource();
        _analysis = cts;
        _busy.IsActive = true;
        _busy.Visibility = Visibility.Visible;
        Canvas.SetLeft(_busy, _selection.Left + (_selection.Width / 2) - 14);
        Canvas.SetTop(_busy, _selection.Top + (_selection.Height / 2) - 14);
        try
        {
            var result = await _analyzer.AnalyzeAsync(region, _settings.Current.ScreenSearch.OcrLanguage, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            _result = result;
            ShowCard(result);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Screen search analysis");
        }
        finally
        {
            if (_analysis == cts)
            {
                _busy.IsActive = false;
                _busy.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void ShowCard(ScreenSearchResult result)
    {
        var panel = new StackPanel { Spacing = 10 };

        // QR codes first: they are the most specific thing found.
        foreach (var code in result.Codes)
        {
            panel.Children.Add(QrSection(code));
        }

        var header = new Grid();
        header.Children.Add(new TextBlock
        {
            Text = Loc.Get(result.HasText ? "Search_TextFound" : result.OcrFailed ? "Search_OcrUnavailable" : "Search_NoText"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 36, 0),
        });
        var close = IconButton("", "Search_Close", Close);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        header.Children.Add(close);
        panel.Children.Insert(0, header);

        if (result.HasText)
        {
            // Explicit height: a read-only TextBox measured before layout would otherwise show a single line.
            var lineCount = result.Ocr.Lines.Count + result.Ocr.Lines.Sum(l => l.Text.Length / 48);
            panel.Children.Add(new TextBox
            {
                Text = result.Text,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = Math.Clamp((lineCount * 19) + 14, 36, 220),
                FontSize = 13,
            });
            ScrollViewer.SetVerticalScrollBarVisibility(panel.Children[^1], ScrollBarVisibility.Auto);

            var find = new TextBox { PlaceholderText = Loc.Get("Search_FindPlaceholder"), FontSize = 13 };
            var count = new TextBlock { FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
            find.TextChanged += (_, _) => Highlight(result, find.Text, count);
            var findRow = new Grid { ColumnSpacing = 8 };
            findRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            findRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            findRow.Children.Add(find);
            Grid.SetColumn(count, 1);
            findRow.Children.Add(count);
            panel.Children.Add(findRow);
        }

        foreach (var url in result.Urls.Take(5))
        {
            panel.Children.Add(LinkRow(url));
        }

        var buttons = new List<Button>();
        if (result.HasText)
        {
            buttons.Add(ActionButton("", "Search_CopyText", () => CopyText(result.Text, sensitive: false, "Search_Copied")));
        }

        buttons.Add(ActionButton("", "Search_CopyImage", () => _ = CopyImageAsync()));
        buttons.Add(ActionButton("", "Search_SaveImage", () => _ = SaveImageAsync()));
        if (result.HasText)
        {
            var web = ActionButton("", "Search_Web", () => OpenUrl(TextFinder.SearchUrl(_settings.Current.ScreenSearch.SearchEngine, result.Text)));
            ToolTipService.SetToolTip(web, Loc.Get("Search_Web_Tip"));
            buttons.Add(web);
        }

        // Two equal columns of actions.
        var actions = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < buttons.Count; i++)
        {
            if (i % 2 == 0)
            {
                actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            Grid.SetRow(buttons[i], i / 2);
            Grid.SetColumn(buttons[i], i % 2);
            actions.Children.Add(buttons[i]);
        }

        panel.Children.Add(actions);
        _status = new TextBlock { FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        panel.Children.Add(_status);

        _card.Child = new ScrollViewer { Content = panel, MaxHeight = Math.Max(240, _root.ActualHeight - 80), Padding = new Thickness(0, 0, 4, 0) };
        _card.Visibility = Visibility.Visible;
        PlaceCard();
    }

    private Border QrSection(QrContent code)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = Loc.Get("Search_QrFound"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 14 });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        switch (code.Kind)
        {
            case QrKind.Url:
                panel.Children.Add(Detail(code.Url!));
                buttons.Children.Add(SmallButton("Search_OpenLink", () => OpenUrl(code.Url!)));
                buttons.Children.Add(SmallButton("Search_CopyLink", () => CopyText(code.Url!, sensitive: false, "Search_Copied")));
                break;
            case QrKind.Wifi:
                panel.Children.Add(Detail(Loc.Format("Search_WifiNetwork", code.Ssid!)
                                          + (code.Security is { } sec ? $" · {sec}" : string.Empty)));
                if (code.Password is { } password)
                {
                    buttons.Children.Add(SmallButton("Search_CopyPassword", () => CopyText(password, sensitive: true, "Search_PasswordCopied")));
                }

                buttons.Children.Add(SmallButton("Search_CopyNetwork", () => CopyText(code.Ssid!, sensitive: false, "Search_Copied")));
                break;
            default:
                panel.Children.Add(Detail(code.Raw));
                buttons.Children.Add(SmallButton("Search_CopyText", () => CopyText(code.Raw, sensitive: false, "Search_Copied")));
                break;
        }

        panel.Children.Add(buttons);
        return new Border
        {
            Child = panel,
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(40, 100, 181, 246)),
        };
    }

    private static TextBlock Detail(string text) => new()
    {
        Text = text,
        FontSize = 12.5,
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = true,
        Opacity = 0.85,
    };

    private Grid LinkRow(string url)
    {
        var row = new Grid { ColumnSpacing = 6 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new FontIcon { Glyph = "", FontSize = 13, Opacity = 0.7 });
        var text = new TextBlock { Text = url, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(text, url);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var open = IconButton("", "Search_OpenLink", () => OpenUrl(url));
        Grid.SetColumn(open, 2);
        row.Children.Add(open);
        var copy = IconButton("", "Search_CopyLink", () => CopyText(url, sensitive: false, "Search_Copied"));
        Grid.SetColumn(copy, 3);
        row.Children.Add(copy);
        return row;
    }

    private static Button ActionButton(string glyph, string key, Action onClick)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14 });
        content.Children.Add(new TextBlock { Text = Loc.Get(key), FontSize = 12.5 });
        var b = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(b, Loc.Get(key));
        b.Click += (_, _) => Safe(onClick, key);
        return b;
    }

    private static Button SmallButton(string key, Action onClick)
    {
        var b = new Button { Content = Loc.Get(key), FontSize = 12, Padding = new Thickness(10, 4, 10, 4) };
        b.Click += (_, _) => Safe(onClick, key);
        return b;
    }

    private static Button IconButton(string glyph, string key, Action onClick)
    {
        var b = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 13 },
            Width = 32,
            Height = 30,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        var label = Loc.Get(key);
        AutomationProperties.SetName(b, label);
        ToolTipService.SetToolTip(b, label);
        b.Click += (_, _) => Safe(onClick, key);
        return b;
    }

    private static void Safe(Action action, string context)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, $"Screen search {context}");
        }
    }

    // ---------------------------------------------------------------- actions

    private void Highlight(ScreenSearchResult result, string query, TextBlock count)
    {
        _highlights.Children.Clear();
        var words = result.Ocr.Words.ToArray();
        var hits = TextFinder.Match(words.Select(w => w.Text).ToArray(), query);
        count.Text = string.IsNullOrWhiteSpace(query) ? string.Empty : Loc.Format("Search_Matches", hits.Count);
        foreach (var i in hits)
        {
            var b = words[i].Bounds;
            var rect = new Rectangle
            {
                Width = (b.Width / _scale) + 4,
                Height = (b.Height / _scale) + 4,
                RadiusX = 3,
                RadiusY = 3,
                Fill = new SolidColorBrush(Color.FromArgb(90, 255, 214, 0)),
                Stroke = new SolidColorBrush(Color.FromArgb(255, 255, 214, 0)),
                StrokeThickness = 1.5,
            };
            Canvas.SetLeft(rect, _selection.Left + (b.X / _scale) - 2);
            Canvas.SetTop(rect, _selection.Top + (b.Y / _scale) - 2);
            _highlights.Children.Add(rect);
        }
    }

    private void CopyText(string text, bool sensitive, string doneKey)
    {
        var package = new DataPackage();
        package.SetText(text);
        if (sensitive)
        {
            // Passwords stay out of the Windows clipboard history, cloud sync and Dynotch's own history.
            Clipboard.SetContentWithOptions(package, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
        }
        else
        {
            Clipboard.SetContent(package);
        }

        Clipboard.Flush();
        ShowStatus(Loc.Get(doneKey));
    }

    private async Task<InMemoryRandomAccessStream?> EncodePngAsync()
    {
        if (_region is null)
        {
            return null;
        }

        var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)_region.Width, (uint)_region.Height, 96, 96, _region.Bgra);
        await encoder.FlushAsync();
        stream.Seek(0);
        return stream;
    }

    private async Task CopyImageAsync()
    {
        var stream = await EncodePngAsync();
        if (stream is null)
        {
            return;
        }

        var package = new DataPackage();
        package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
        Clipboard.SetContent(package);
        Clipboard.Flush();
        ShowStatus(Loc.Get("Search_ImageCopied"));
    }

    private async Task SaveImageAsync()
    {
        try
        {
            using var stream = await EncodePngAsync();
            if (stream is null)
            {
                return;
            }

            Directory.CreateDirectory(_saveFolder);
            var name = "Dynotch " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture);
            var path = System.IO.Path.Combine(_saveFolder, name + ".png");
            for (var i = 2; File.Exists(path); i++)
            {
                path = System.IO.Path.Combine(_saveFolder, $"{name} ({i}).png");
            }

            var bytes = new byte[stream.Size];
            using (var reader = new DataReader(stream.GetInputStreamAt(0)))
            {
                await reader.LoadAsync((uint)stream.Size);
                reader.ReadBytes(bytes);
            }

            await File.WriteAllBytesAsync(path, bytes);
            ShowStatus(Loc.Format("Search_Saved", path));
            FileOpener.Reveal(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.LogWarning($"Screen search image could not be saved: {ex.Message}");
            ShowStatus(Loc.Get("Search_SaveFailed"));
        }
    }

    /// <summary>Only http/https links are ever opened.</summary>
    private void OpenUrl(string url)
    {
        if (TextFinder.TryNormalizeUrl(url, out var safe))
        {
            Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true });
            Close();
        }
    }

    private void ShowStatus(string text)
    {
        if (_status is not null)
        {
            _status.Text = text;
            _status.Visibility = Visibility.Visible;
        }
    }

    // ---------------------------------------------------------------- layout

    private void PlaceCard()
    {
        _card.Measure(new Windows.Foundation.Size(CardWidth, _root.ActualHeight));
        var h = Math.Min(_card.DesiredSize.Height, _root.ActualHeight - 32);
        var s = _selection;
        double x;
        if (s.Right + 16 + CardWidth <= _root.ActualWidth - 16)
        {
            x = s.Right + 16;
        }
        else if (s.Left - 16 - CardWidth >= 16)
        {
            x = s.Left - 16 - CardWidth;
        }
        else
        {
            x = Math.Clamp(s.Left, 16, _root.ActualWidth - CardWidth - 16);
        }

        var y = Math.Clamp(s.Top, 16, Math.Max(16, _root.ActualHeight - h - 16));
        Canvas.SetLeft(_card, x);
        Canvas.SetTop(_card, y);
    }

    private void Layout()
    {
        var w = _root.ActualWidth;
        var h = _root.ActualHeight;
        var s = _selection;
        if (s.Width <= 0 || s.Height <= 0)
        {
            Place(_shade[0], 0, 0, w, h);
            Place(_shade[1], 0, 0, 0, 0);
            Place(_shade[2], 0, 0, 0, 0);
            Place(_shade[3], 0, 0, 0, 0);
            _frame.Visibility = Visibility.Collapsed;
            return;
        }

        Place(_shade[0], 0, 0, w, s.Top);
        Place(_shade[1], 0, s.Bottom, w, h - s.Bottom);
        Place(_shade[2], 0, s.Top, s.Left, s.Height);
        Place(_shade[3], s.Right, s.Top, w - s.Right, s.Height);
        Place(_frame, s.Left, s.Top, s.Width, s.Height);
        _frame.Visibility = Visibility.Visible;
    }

    private static void Place(FrameworkElement e, double x, double y, double w, double h)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        e.Width = Math.Max(0, w);
        e.Height = Math.Max(0, h);
    }

    private sealed partial class CrossGrid : Grid
    {
        public CrossGrid() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Cross);
    }
}
