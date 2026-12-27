using Dynotch.App.Platform;
using Dynotch.Core.Islands;
using Dynotch.Core.Layout;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace Dynotch.App.Island;

/// <summary>
/// The always-on-top, transparent, non-activating host window of the island.
/// </summary>
/// <remarks>
/// The window is sized once for the largest state (the panel) and never resized during animations.
/// The visible shape is drawn by <see cref="IslandSurface"/> on the GPU; a Win32 window region restricts
/// input to the island's bounds so clicks around it reach the windows underneath.
/// </remarks>
public sealed partial class IslandWindow : Window
{
    private const double ShadowPadding = 24;
    private const double HitSlop = 2;

    private readonly SettingsService _settings;
    private readonly IslandStateMachine _states;
    private readonly IslandInteractionController _interaction;
    private readonly Win32DisplayService _displays;
    private readonly ILogger _log;
    private readonly DispatcherQueue _dispatcher;
    private readonly WindowSubclass _subclass;
    private readonly MonitorTracker _monitors;
    private readonly TopmostKeeper _topmost;
    private readonly IslandSurface _surface;
    private readonly DispatcherQueueTimer _regionTimer;
    private readonly DispatcherQueueTimer _relayoutTimer;
    private readonly DispatcherQueueTimer _hideTimer;
    private readonly Dynotch.Core.Themes.ThemeService _themes;
    private double _themeExtent;

    private PlacementResult? _placement;
    private IslandPresentation _shown;
    private DipSize _shownSize;
    private DipRect _region;
    private DipRect _pendingRegion;
    private bool _windowVisible;
    private bool _closingAllowed;

    internal IslandWindow(IServiceProvider services)
    {
        InitializeComponent();

        _settings = services.GetRequiredService<SettingsService>();
        _states = services.GetRequiredService<IslandStateMachine>();
        _interaction = services.GetRequiredService<IslandInteractionController>();
        _displays = services.GetRequiredService<Win32DisplayService>();
        _log = services.GetRequiredService<ILogger<IslandWindow>>();
        _time = services.GetRequiredService<TimeProvider>();
        var media = services.GetRequiredService<Dynotch.Core.Media.MediaModule>();
        var notifications = services.GetRequiredService<Dynotch.Core.Notifications.NotificationModule>();
        var clipboard = services.GetRequiredService<Dynotch.Core.Clipboard.ClipboardModule>();
        var files = services.GetRequiredService<Dynotch.Core.FileTray.FileTrayModule>();
        var widgetLayouts = services.GetRequiredService<Dynotch.Core.Widgets.WidgetLayoutService>();
        _themes = services.GetRequiredService<Dynotch.Core.Themes.ThemeService>();
        _dispatcher = DispatcherQueue;
        _themes.Changed += (_, _) => _dispatcher.TryEnqueue(() => ApplyTheme(relayout: true));

        Hwnd = WindowNative.GetWindowHandle(this);
        ConfigureChrome();
        SystemBackdrop = new TransparentBackdrop();

        _subclass = new WindowSubclass(Hwnd);
        _subclass.MessageReceived += OnWindowMessage;
        // Re-run the frame calculation now that WM_NCCALCSIZE is handled.
        Native.SetWindowPos(Hwnd, 0, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_FRAMECHANGED);

        _surface = new IslandSurface(SurfaceHost, ContentHost);
        _monitors = new MonitorTracker(_displays, _dispatcher, Hwnd);
        _monitors.CandidateChanged += (_, _) => ScheduleRelayout();
        _topmost = new TopmostKeeper(Hwnd, log: message => _log.LogInformation("{Message}", message));
        InitializeYield();

        _regionTimer = CreateTimer(() => SetRegion(_pendingRegion));
        _relayoutTimer = CreateTimer(Relayout);
        _hideTimer = CreateTimer(HideWindowIfStillHidden);
        InitializeContentTimers();
        InitializeMedia(media);
        InitializeNotifications(notifications);
        InitializeClipboard(clipboard);
        InitializeFiles(files);
        InitializePanelViews();
        InitializeLyrics();
        InitializeRecording(services.GetRequiredService<Dynotch.App.Recording.RecordingController>());
        InitializeDownloads(services.GetRequiredService<Dynotch.Core.Browser.BrowserDownloadsModule>());
        InitializeDiscord(services.GetRequiredService<Dynotch.Core.Discord.DiscordModule>());
        InitializeTimers(services.GetRequiredService<Dynotch.Core.Timers.TimersModule>());
        InitializeControlCenter(services.GetRequiredService<Dynotch.Core.ControlCenter.ControlCenterModule>());
        InitializePrivacy(services.GetRequiredService<Dynotch.Core.Privacy.PrivacyModule>());
        InitializeBluetooth(services.GetRequiredService<Dynotch.Core.Bluetooth.BluetoothModule>());
        InitializeProductivity(
            services.GetRequiredService<Dynotch.Core.Productivity.TasksModule>(),
            services.GetRequiredService<Dynotch.Core.Productivity.NotesModule>(),
            services.GetRequiredService<Dynotch.Core.Productivity.QuickLaunchModule>());
        InitializeWidgets(widgetLayouts, services.GetRequiredService<Dynotch.Core.SystemMonitor.SystemMonitorService>());
        InitializeHeader();

        Root.PointerEntered += OnPointerEntered;
        Root.PointerExited += OnPointerExited;
        Root.Tapped += OnTapped;

        _settings.Changed += OnSettingsChanged;
        _states.StateChanged += OnStateChanged;
        _interaction.PresentationChanged += OnPresentationChanged;
        _displays.DisplaysChanged += (_, _) => _dispatcher.TryEnqueue(ScheduleRelayout);
        AppWindow.Closing += (_, e) => e.Cancel = !_closingAllowed;

        _shown = _interaction.Presentation;
        ApplySettings(_settings.Current);
        RefreshContent();
    }

    internal nint Hwnd { get; }

    internal WindowSubclass Subclass => _subclass;

    /// <summary>The user asked for the settings window from inside the island.</summary>
    internal event EventHandler? SettingsRequested;

    /// <summary>Pause state changed from inside the island (keeps the tray menu in sync).</summary>
    internal event EventHandler? PauseToggled;

    // ---------------------------------------------------------------- window chrome

    private void ConfigureChrome()
    {
        AppWindow.Title = "Dynotch";
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
        }

        // A pure popup: SetBorderAndTitleBar(false, false) still leaves WS_DLGFRAME (a 3 px frame on every side,
        // visible as a light line when the notch touches the screen edge). Remove every frame style.
        var style = (long)Native.GetWindowLongPtr(Hwnd, Native.GWL_STYLE);
        style = (style | Native.WS_POPUP)
                & ~(Native.WS_CAPTION | Native.WS_THICKFRAME | Native.WS_SYSMENU | Native.WS_MINIMIZEBOX | Native.WS_MAXIMIZEBOX);
        Native.SetWindowLongPtr(Hwnd, Native.GWL_STYLE, (nint)style);

        // Tool window: no taskbar button / Alt+Tab entry. No-activate: clicking the island never steals focus.
        var ex = (long)Native.GetWindowLongPtr(Hwnd, Native.GWL_EXSTYLE);
        ex = (ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)
             & ~(Native.WS_EX_APPWINDOW | Native.WS_EX_WINDOWEDGE | Native.WS_EX_DLGMODALFRAME | Native.WS_EX_CLIENTEDGE | Native.WS_EX_STATICEDGE);
        Native.SetWindowLongPtr(Hwnd, Native.GWL_EXSTYLE, (nint)ex);

        // Apply the frame change now.
        Native.SetWindowPos(Hwnd, 0, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_FRAMECHANGED);

        // Windows 11 draws rounded corners and a 1px border on top-level windows; the island draws its own.
        // These attributes do not exist on Windows 10, where the call fails harmlessly.
        var corner = Native.DWMWCP_DONOTROUND;
        Native.DwmSetWindowAttribute(Hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        var border = Native.DWMWA_COLOR_NONE;
        Native.DwmSetWindowAttribute(Hwnd, Native.DWMWA_BORDER_COLOR, ref border, sizeof(int));

        ConfigureDwmTransparency();
    }

    /// <summary>
    /// Enables per-pixel alpha for the window surface: DWM honours the alpha channel once blur-behind is enabled
    /// (with an empty, off-screen blur region, so nothing is actually blurred). Background erases paint black,
    /// which DWM then treats as fully transparent. The XAML content draws on top through a transparent backdrop.
    /// </summary>
    private void ConfigureDwmTransparency()
    {
        var margins = new Native.MARGINS();
        Native.DwmExtendFrameIntoClientArea(Hwnd, ref margins);

        var emptyRegion = Native.CreateRectRgn(-2, -2, -1, -1);
        var blur = new Native.DWM_BLURBEHIND { dwFlags = Native.DWM_BB_ENABLE | Native.DWM_BB_BLURREGION, fEnable = true, hRgnBlur = emptyRegion };
        Native.DwmEnableBlurBehindWindow(Hwnd, ref blur);
        Native.DeleteObject(emptyRegion);
    }

    internal void ShowIsland()
    {
        _hideTimer.Stop();
        if (!_windowVisible)
        {
            AppWindow.Show(activateWindow: false);
            _windowVisible = true;
        }
    }

    private void HideWindowIfStillHidden()
    {
        if (_interaction.IsUserHidden && _shown == IslandPresentation.Hidden && _windowVisible)
        {
            AppWindow.Hide();
            _windowVisible = false;
        }
    }

    internal void Shutdown()
    {
        _closingAllowed = true;
        _settings.Changed -= OnSettingsChanged;
        _states.StateChanged -= OnStateChanged;
        _interaction.PresentationChanged -= OnPresentationChanged;
        StopContentTimers();
        _regionTimer.Stop();
        _relayoutTimer.Stop();
        _hideTimer.Stop();
        _monitors.Dispose();
        _topmost.Dispose();
        ShutdownYield();
        _subclass.Dispose();
        Close();
    }

    // ---------------------------------------------------------------- layout

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        // Only island-related sections affect this window (e.g. the first-run flag must not trigger a relayout).
        if (e.Previous.Island == e.Current.Island
            && e.Previous.Interaction == e.Current.Interaction
            && e.Previous.Animation == e.Current.Animation)
        {
            return;
        }

        if (_dispatcher.HasThreadAccess)
        {
            ApplySettings(e.Current);
        }
        else
        {
            _dispatcher.TryEnqueue(() => ApplySettings(_settings.Current));
        }
    }

    private void ApplySettings(AppSettings settings)
    {
        _interaction.SetOptions(settings.Interaction.ToOptions());
        _monitors.Configure(settings.Island.MonitorMode, settings.Island.MonitorDeviceName);
        RefreshYield();
        ApplyTheme(relayout: false);
        Relayout();
    }

    /// <summary>Applies the effective theme (active or the editor's live preview) to the whole island.</summary>
    /// <summary>"Reduce motion" in Dynotch, or Windows animation effects turned off.</summary>
    private bool ReduceMotion => _settings.Current.Animation.ReduceMotion || Platform.SystemAccessibility.AnimationsOff;

    private void ApplyTheme(bool relayout)
    {
        // Windows high contrast wins over the chosen theme (spec §47).
        var highContrast = Platform.SystemAccessibility.HighContrast;
        var theme = highContrast ? Platform.SystemAccessibility.ToHighContrast(_themes.Effective) : _themes.Effective;
        IslandPalette.Apply(Root.Resources, theme, highContrast);
        _surface.SetTheme(theme, _settings.Current.Island.Opacity);
        ThemeScope.FontFamily = new FontFamily(theme.FontFamily);
        Root.RequestedTheme = theme.IsLight ? ElementTheme.Light : ElementTheme.Dark;
        _themeExtent = theme.ShadowIntensity > 0 ? theme.ShadowSize + theme.BorderThickness : theme.BorderThickness;
        if (relayout)
        {
            ApplyPresentation(_shown, animate: false); // refresh the input region for the new glow size
            RefreshContent();
        }
    }

    private void ScheduleRelayout()
    {
        _relayoutTimer.Interval = TimeSpan.FromMilliseconds(250);
        _relayoutTimer.Start();
    }

    private void Relayout()
    {
        _relayoutTimer.Stop();
        var display = _monitors.Resolve();
        if (display is null)
        {
            _log.LogWarning("No monitor available; island layout skipped.");
            return;
        }

        var s = _settings.Current.Island;
        var max = new DipSize(s.PanelWidth * s.Scale, s.PanelHeight * s.Scale);
        _placement = IslandPlacementCalculator.Compute(new PlacementInput(
            display.Bounds, display.WorkArea, display.Scale, s.Anchor, s.Style, s.Margin, max, ShadowPadding));

        var r = _placement.WindowRect;
        AppWindow.MoveAndResize(new RectInt32(r.X, r.Y, r.Width, r.Height));
        _log.LogDebug("Island placed on {Device} at {Rect} (scale {Scale}).", display.DeviceName, r, display.Scale);

        var pad = _placement.Padding;
        ContentHost.Margin = new Thickness(pad.Left, pad.Top, pad.Right, pad.Bottom);
        var h = _placement.Alignment.X switch { 0 => HorizontalAlignment.Left, 1 => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
        var v = _placement.Alignment.Y switch { 0 => VerticalAlignment.Top, 1 => VerticalAlignment.Bottom, _ => VerticalAlignment.Center };
        ConfigureView(CompactView, CompactInner, CompactWidthSetting(), s.CompactHeight, s.Scale, h, v);
        var expanded = ExpandedSize();
        ConfigureView(ExpandedView, ExpandedInner, expanded.Width, expanded.Height, s.Scale, h, v);
        ConfigureView(PanelView, PanelInner, s.PanelWidth, s.PanelHeight, s.Scale, h, v);

        _surface.SetLayout(_placement);
        _region = default;
        ApplyPresentation(_shown, animate: false);
    }

    private static void ConfigureView(Viewbox view, FrameworkElement inner, double width, double height, double scale, HorizontalAlignment h, VerticalAlignment v)
    {
        inner.Width = width;
        inner.Height = height;
        view.Width = width * scale;
        view.Height = height * scale;
        view.HorizontalAlignment = h;
        view.VerticalAlignment = v;
    }

    private DipSize SizeFor(IslandPresentation presentation)
    {
        var s = _settings.Current.Island;
        return presentation switch
        {
            IslandPresentation.Expanded => new DipSize(ExpandedSize().Width * s.Scale, ExpandedSize().Height * s.Scale),
            IslandPresentation.Panel => new DipSize(s.PanelWidth * s.Scale, s.PanelHeight * s.Scale),
            _ when LineMode => LineSize(),
            _ => new DipSize(CompactWidthSetting() * s.Scale, s.CompactHeight * s.Scale),
        };
    }

    // ---------------------------------------------------------------- presentation

    private void OnPresentationChanged(object? sender, IslandPresentationChangedEventArgs e) =>
        _dispatcher.TryEnqueue(() =>
        {
            var current = _interaction.Presentation; // coalesce bursts
            if (current != _shown)
            {
                ApplyPresentation(current, animate: true);
            }
        });

    private void ApplyPresentation(IslandPresentation presentation, bool animate)
    {
        if (_placement is null)
        {
            return;
        }

        var settings = _settings.Current;
        if (presentation == IslandPresentation.Expanded)
        {
            RefreshActivity(); // a notification sizes the expanded island to its message: lay it out first
        }

        var size = SizeFor(presentation);
        _log.LogDebug("Presentation {From} -> {To} (animate: {Animate}).", _shown, presentation, animate);
        var radius = presentation is IslandPresentation.Compact or IslandPresentation.Hidden
            ? size.Height / 2
            : Math.Min(settings.Island.CornerRadius * settings.Island.Scale, size.Height / 2);
        var speed = settings.Animation.Speed;
        var growing = size.Width * size.Height > _shownSize.Width * _shownSize.Height;

        // The line takes the theme accent: thin as it is, it must still say "the island is here".
        var lineShown = LineMode && presentation is IslandPresentation.Compact;
        _surface.SetLine(lineShown ? LineColor() : null);
        _surface.TransitionTo(size, radius, presentation != IslandPresentation.Hidden,
            animate && !settings.Animation.ReduceMotion && !Platform.SystemAccessibility.AnimationsOff, speed);

        var target = presentation switch
        {
            IslandPresentation.Expanded => (FrameworkElement)ExpandedView,
            IslandPresentation.Panel => PanelView,
            _ => CompactView,
        };

        foreach (var view in new FrameworkElement[] { CompactView, ExpandedView, PanelView })
        {
            // As a thin line the compact island shows no content.
            var show = view == target && presentation != IslandPresentation.Hidden
                       && !(view == CompactView && LineMode);
            view.IsHitTestVisible = show;
            _surface.AnimateContent(view, show, animate, speed, delayed: growing);
        }

        if (_shown == IslandPresentation.Panel && presentation != IslandPresentation.Panel)
        {
            OnPresentationLeftPanel();
        }

        _shown = presentation;
        _shownSize = size;
        UpdateRegion(presentation, size, animate, speed);

        if (presentation == IslandPresentation.Hidden && _interaction.IsUserHidden)
        {
            _hideTimer.Interval = TimeSpan.FromMilliseconds(animate ? 260 / speed : 1);
            _hideTimer.Start();
        }
        else
        {
            ShowIsland();
        }

        RefreshActivity(); // e.g. stop the equalizer while hidden
        UpdateMarquees();   // only the visible view scrolls
        ShowWelcomeIfPending();
        UpdateWidgetActivity();
        UpdateTickTimer();
    }

    /// <summary>
    /// Input region = island bounds. While shrinking, keep the larger region until the animation settles so the
    /// pointer does not "fall through" the still-visible shape.
    /// </summary>
    private void UpdateRegion(IslandPresentation presentation, DipSize size, bool animate, double speed)
    {
        if (_placement is null)
        {
            return;
        }

        // In Smart mode the hidden island still listens for hover at its compact footprint.
        var hitSize = presentation == IslandPresentation.Hidden ? SizeFor(IslandPresentation.Compact) : size;
        var canvas = new DipRect(0, 0, _placement.CanvasSize.Width, _placement.CanvasSize.Height);
        // The region also clips rendering, so it must include the theme's border and glow.
        // As a thin line it must not reach over what is under it (its glow is cut instead).
        var line = LineMode && presentation is IslandPresentation.Compact or IslandPresentation.Hidden;
        var target = _placement.IslandRect(hitSize).Inflate(line ? HitSlop : Math.Max(HitSlop, _themeExtent)).Intersect(canvas);

        var now = animate && _region.Width > 0 ? _region.Union(target) : target;
        SetRegion(now);

        if (now != target)
        {
            _pendingRegion = target;
            _regionTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(450 / speed, 30, 2000));
            _regionTimer.Start();
        }
        else
        {
            _regionTimer.Stop();
        }
    }

    private void SetRegion(DipRect rect)
    {
        _regionTimer.Stop();
        var scale = Native.GetDpiForWindow(Hwnd) / 96.0;
        if (scale <= 0)
        {
            scale = 1;
        }

        _region = rect;
        if (_altThrough)
        {
            return; // Alt is held: the island lets clicks through until it is released (IslandWindow.Yield)
        }

        var px = rect.ToPixels(scale);
        var region = Native.CreateRectRgn(px.X, px.Y, px.Right, px.Bottom);
        if (Native.SetWindowRgn(Hwnd, region, true) == 0)
        {
            Native.DeleteObject(region); // on success the system owns the region
        }

        _log.LogTrace("Input region set to {Rect} DIP ({Pixels} px).", rect, px);
    }

    // ---------------------------------------------------------------- input

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _log.LogTrace("Pointer entered.");
        if (YieldOnPointerEntered())
        {
            _interaction.PointerEntered();
        }
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        // Exited also bubbles up when moving between child elements, and when the pointer leaves the window quickly
        // XAML reports the last position *inside* it. Ask Win32 where the cursor really is.
        var over = IsCursorOverIsland();
        _log.LogTrace("Pointer exited (cursor still over island: {Over}).", over);
        if (!over)
        {
            YieldOnPointerExited();
            _interaction.PointerExited();
        }
    }

    private bool IsCursorOverIsland()
    {
        if (!Native.GetCursorPos(out var cursor))
        {
            return false;
        }

        var scale = Native.GetDpiForWindow(Hwnd) / 96.0;
        var origin = AppWindow.Position;
        var px = _region.Inflate(-1).ToPixels(scale <= 0 ? 1 : scale);
        var inside = px.Contains(cursor.X - origin.X, cursor.Y - origin.Y);
        _log.LogTrace("Cursor {X},{Y}; window origin {OX},{OY}; region {Region} px; inside {Inside}.", cursor.X, cursor.Y, origin.X, origin.Y, px, inside);
        return inside;
    }

    private void OnTapped(object sender, TappedRoutedEventArgs e)
    {
        for (var node = e.OriginalSource as DependencyObject; node is not null && node != Root; node = VisualTreeHelper.GetParent(node))
        {
            if (node is ButtonBase or RangeBase or TextBox)
            {
                return; // buttons and sliders handle their own input
            }
        }

        if (TryHandleRecordingTap())
        {
            return;
        }

        _log.LogTrace("Island tapped.");
        _interaction.Clicked();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        _interaction.Collapse();
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnHideClick(object sender, RoutedEventArgs e) => _interaction.SetUserHidden(true);

    private void OnPauseClick(object sender, RoutedEventArgs e)
    {
        _interaction.SetPaused(!_interaction.IsPaused);
        RefreshContent();
        PauseToggled?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------- Win32 messages

    private void OnWindowMessage(object? sender, WindowMessageEventArgs e)
    {
        switch (e.Message)
        {
            case Native.WM_ERASEBKGND when e.WParam != 0:
                if (Native.GetClientRect(Hwnd, out var client))
                {
                    Native.FillRect(e.WParam, ref client, Native.GetStockObject(Native.BLACK_BRUSH));
                }

                e.Result = 1;
                e.Handled = true;
                break;
            case Native.WM_DWMCOMPOSITIONCHANGED:
                ConfigureDwmTransparency();
                break;
            case Native.WM_NCCALCSIZE when e.WParam != 0:
                // No non-client area at all: the client rect is the whole window, even if a frame style comes back.
                e.Result = 0;
                e.Handled = true;
                break;
            case Native.WM_ACTIVATE when (Native.LoWord(e.WParam) & 0xFFFF) == Native.WA_INACTIVE:
                _dispatcher.TryEnqueue(ExitKeyboardMode); // the user clicked elsewhere
                break;
            case Native.WM_MOUSEACTIVATE when _keyboardMode:
                break; // allow activation while typing
            case Native.WM_MOUSEACTIVATE:
                e.Result = Native.MA_NOACTIVATE;
                e.Handled = true;
                break;
            case Native.WM_DISPLAYCHANGE:
            case Native.WM_DPICHANGED:
                _displays.NotifyChanged();
                break;
            case Native.WM_SETTINGCHANGE when (uint)e.WParam == Native.SPI_SETWORKAREA:
                _displays.NotifyChanged();
                break;
            case Native.WM_SETTINGCHANGE when (uint)e.WParam == Platform.SystemAccessibility.SPI_SETHIGHCONTRAST:
                _dispatcher.TryEnqueue(() => ApplyTheme(relayout: true));
                break;
            case WM_WINDOWPOSCHANGED or WM_STYLECHANGED:
                _topmost?.CheckSoon(); // null while the window is being set up
                break;
            case WM_TIMECHANGE:
                _dispatcher.TryEnqueue(RefreshContent);
                break;
        }
    }

    private const uint WM_TIMECHANGE = 0x001E;
    private const uint WM_WINDOWPOSCHANGED = 0x0047, WM_STYLECHANGED = 0x007D;

    private DispatcherQueueTimer CreateTimer(Action onTick)
    {
        var timer = _dispatcher.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            try
            {
                onTick();
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Island timer callback failed.");
            }
        };
        return timer;
    }
}
