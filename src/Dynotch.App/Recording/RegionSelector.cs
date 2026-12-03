using Dynotch.App.Platform;
using Dynotch.Core.Displays;
using Dynotch.Core.Layout;
using Dynotch.Core.Localization;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace Dynotch.App.Recording;

/// <summary>
/// Full-screen overlay on one monitor where the user drags the rectangle to record. The screen is dimmed except the
/// selection, which stays perfectly clear (per-pixel transparent window). Esc or right-click cancels.
/// </summary>
internal sealed class RegionSelector
{
    private const double MinSize = 16; // DIP

    private readonly DisplayInfo _display;
    private readonly TaskCompletionSource<PixelRect?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Window _window = new();
    private readonly CrossGrid _root = new() { Background = new SolidColorBrush(Colors.Transparent) };
    private readonly Canvas _canvas = new();
    private readonly Rectangle[] _shade = new Rectangle[4];
    private readonly Rectangle _frame = new() { Stroke = new SolidColorBrush(Colors.White), StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
    private readonly Border _sizeLabel = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(220, 20, 20, 24)),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(8, 3, 8, 3),
        Visibility = Visibility.Collapsed,
    };

    private readonly TextBlock _sizeText = new() { Foreground = new SolidColorBrush(Colors.White), FontSize = 12 };
    private WindowSubclass? _subclass;
    private Windows.Foundation.Point? _start;
    private Windows.Foundation.Rect _selection;

    private RegionSelector(DisplayInfo display) => _display = display;

    /// <summary>Lets the user draw a region on <paramref name="display"/>. Returns the rectangle in monitor pixels, or null.</summary>
    public static Task<PixelRect?> PickAsync(DisplayInfo display)
    {
        var selector = new RegionSelector(display);
        selector.Show();
        return selector._result.Task;
    }

    private void Show()
    {
        var hwnd = WindowNative.GetWindowHandle(_window);
        _window.Title = Loc.Get("Rec_SelectRegion");
        _window.AppWindow.IsShownInSwitchers = false;
        if (_window.AppWindow.Presenter is OverlappedPresenter presenter)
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
            switch (e.Message)
            {
                case Native.WM_ERASEBKGND when e.WParam != 0:
                    if (Native.GetClientRect(hwnd, out var client))
                    {
                        Native.FillRect(e.WParam, ref client, Native.GetStockObject(Native.BLACK_BRUSH));
                    }

                    e.Result = 1;
                    e.Handled = true;
                    break;
                case Native.WM_NCCALCSIZE when e.WParam != 0:
                    e.Result = 0;
                    e.Handled = true;
                    break;
            }
        };

        // Per-pixel alpha (same technique as the island): DWM honours alpha once blur-behind is on with an empty region.
        var corner = Native.DWMWCP_DONOTROUND;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        var border = Native.DWMWA_COLOR_NONE;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_BORDER_COLOR, ref border, sizeof(int));
        var margins = new Native.MARGINS();
        Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);
        var emptyRegion = Native.CreateRectRgn(-2, -2, -1, -1);
        var blur = new Native.DWM_BLURBEHIND { dwFlags = Native.DWM_BB_ENABLE | Native.DWM_BB_BLURREGION, fEnable = true, hRgnBlur = emptyRegion };
        Native.DwmEnableBlurBehindWindow(hwnd, ref blur);
        Native.DeleteObject(emptyRegion);
        _window.SystemBackdrop = new TransparentBackdrop();

        for (var i = 0; i < _shade.Length; i++)
        {
            _shade[i] = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)) };
            _canvas.Children.Add(_shade[i]);
        }

        _canvas.Children.Add(_frame);
        _sizeLabel.Child = _sizeText;
        _canvas.Children.Add(_sizeLabel);
        _root.Children.Add(_canvas);
        _root.Children.Add(Hint());
        _root.PointerPressed += OnPressed;
        _root.PointerMoved += OnMoved;
        _root.PointerReleased += OnReleased;
        _root.KeyDown += OnKeyDown;
        _root.IsTabStop = true;
        _root.SizeChanged += (_, _) => Layout();
        _window.Content = _root;
        _window.Closed += (_, _) =>
        {
            _subclass?.Dispose();
            _result.TrySetResult(null);
        };

        var b = _display.Bounds;
        _window.AppWindow.MoveAndResize(new RectInt32(b.X, b.Y, b.Width, b.Height));
        _window.Activate();
        WindowActivation.BringToFront(hwnd);
        _root.Loaded += (_, _) => _root.Focus(FocusState.Programmatic);
    }

    private FrameworkElement Hint()
    {
        var text = new TextBlock
        {
            Text = Loc.Get("Rec_RegionHint"),
            Foreground = new SolidColorBrush(Colors.White),
            FontSize = 14,
        };
        return new Border
        {
            Child = text,
            Background = new SolidColorBrush(Color.FromArgb(225, 20, 20, 24)),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(18, 9, 18, 9),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 64, 0, 0),
            IsHitTestVisible = false,
        };
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(_root);
        if (point.Properties.IsRightButtonPressed)
        {
            Finish(null);
            return;
        }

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
        var x = Math.Clamp(p.X, 0, _root.ActualWidth);
        var y = Math.Clamp(p.Y, 0, _root.ActualHeight);
        _selection = new Windows.Foundation.Rect(new Windows.Foundation.Point(start.X, start.Y), new Windows.Foundation.Point(x, y));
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
            Layout();
            return; // a click, not a drag: keep waiting
        }

        var scale = _root.XamlRoot?.RasterizationScale ?? 1.0;
        var rect = new PixelRect(
            (int)Math.Round(_selection.X * scale),
            (int)Math.Round(_selection.Y * scale),
            (int)Math.Round(_selection.Width * scale),
            (int)Math.Round(_selection.Height * scale));
        Finish(rect);
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            Finish(null);
        }
    }

    private void Finish(PixelRect? rect)
    {
        _result.TrySetResult(rect);
        _window.Close();
    }

    /// <summary>Dark shade everywhere except the selection (four rectangles around it).</summary>
    private void Layout()
    {
        var w = _root.ActualWidth;
        var h = _root.ActualHeight;
        var s = _selection;
        var has = s.Width > 0 && s.Height > 0;
        if (!has)
        {
            Place(_shade[0], 0, 0, w, h);
            Place(_shade[1], 0, 0, 0, 0);
            Place(_shade[2], 0, 0, 0, 0);
            Place(_shade[3], 0, 0, 0, 0);
            _frame.Visibility = Visibility.Collapsed;
            _sizeLabel.Visibility = Visibility.Collapsed;
            return;
        }

        Place(_shade[0], 0, 0, w, s.Top);
        Place(_shade[1], 0, s.Bottom, w, h - s.Bottom);
        Place(_shade[2], 0, s.Top, s.Left, s.Height);
        Place(_shade[3], s.Right, s.Top, w - s.Right, s.Height);
        Place(_frame, s.Left, s.Top, s.Width, s.Height);
        _frame.Visibility = Visibility.Visible;

        var scale = _root.XamlRoot?.RasterizationScale ?? 1.0;
        _sizeText.Text = $"{Math.Round(s.Width * scale)} × {Math.Round(s.Height * scale)}";
        _sizeLabel.Visibility = Visibility.Visible;
        Canvas.SetLeft(_sizeLabel, s.Left);
        Canvas.SetTop(_sizeLabel, s.Bottom + 32 < h ? s.Bottom + 8 : Math.Max(0, s.Top - 30));
    }

    private static void Place(FrameworkElement e, double x, double y, double w, double h)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        e.Width = Math.Max(0, w);
        e.Height = Math.Max(0, h);
    }

    /// <summary>A grid with the cross-hair cursor (ProtectedCursor is only settable from a subclass).</summary>
    private sealed partial class CrossGrid : Grid
    {
        public CrossGrid() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Cross);
    }
}
