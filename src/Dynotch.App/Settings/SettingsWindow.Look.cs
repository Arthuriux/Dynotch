using Dynotch.App.Platform;
using Dynotch.Core.Settings;
using Dynotch.Core.Themes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dynotch.App.Settings;

/// <summary>
/// Look of the settings window (Configuración → Apariencia → Ventana de configuración): light/dark or the island
/// theme, Windows 11 material, menu position, island accent and compact cards. Applied live.
/// </summary>
public sealed partial class SettingsWindow
{
    // Template keys that use the accent color, by role (lightweight styling of the Fluent controls).
    private static readonly string[] AccentFill =
    [
        "AccentFillColorDefaultBrush", "ToggleSwitchFillOn", "ToggleSwitchStrokeOn", "SliderTrackValueFill", "SliderThumbBackground",
        "NavigationViewSelectionIndicatorForeground", "AccentButtonBackground", "CheckBoxCheckBackgroundFillChecked",
        "CheckBoxCheckBackgroundStrokeChecked", "RadioButtonOuterEllipseCheckedFill", "RadioButtonOuterEllipseCheckedStroke",
        "ProgressBarForeground", "ComboBoxItemPillFillBrush", "ListViewItemSelectionIndicatorBrush",
    ];

    private static readonly string[] AccentFillHover =
    [
        "AccentFillColorSecondaryBrush", "ToggleSwitchFillOnPointerOver", "SliderTrackValueFillPointerOver", "SliderThumbBackgroundPointerOver",
        "AccentButtonBackgroundPointerOver", "CheckBoxCheckBackgroundFillCheckedPointerOver", "RadioButtonOuterEllipseCheckedFillPointerOver",
    ];

    private static readonly string[] AccentFillPressed =
    [
        "AccentFillColorTertiaryBrush", "ToggleSwitchFillOnPressed", "SliderTrackValueFillPressed", "SliderThumbBackgroundPressed",
        "AccentButtonBackgroundPressed", "CheckBoxCheckBackgroundFillCheckedPressed", "RadioButtonOuterEllipseCheckedFillPressed",
    ];

    private static readonly string[] AccentText =
    [
        "AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush", "HyperlinkButtonForeground",
    ];

    private static readonly string[] OnAccent =
    [
        "TextOnAccentFillColorPrimaryBrush", "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed",
        "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed",
        "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundCheckedPressed",
        "RadioButtonCheckGlyphFill", "RadioButtonCheckGlyphFillPointerOver", "RadioButtonCheckGlyphFillPressed",
    ];

    private static ElementTheme s_theme = ElementTheme.Dark;
    private static ResourceDictionary? s_overrides;

    private SettingsWindowLook? _look;
    private string? _lookKey;
    private string? _pageKey;

    // What is applied now, so a change only touches what it needs (see ApplyLookNow).
    private string? _themeKey;
    private SettingsWindowBackdrop? _backdropKind;
    private bool _backdropApplied;

    /// <summary>
    /// A theme brush as the settings window shows it now (its light/dark and island accent), for pages built in code:
    /// <c>Application.Current.Resources</c> would give the brush of the Windows theme, not of this window.
    /// </summary>
    internal static Brush ThemeBrush(string key)
    {
        var theme = s_theme == ElementTheme.Light ? "Light" : "Dark";
        if (s_overrides is not null && s_overrides.ThemeDictionaries.TryGetValue(theme, out var t) && t is ResourceDictionary own && own.TryGetValue(key, out var hit) && hit is Brush brush)
        {
            return brush;
        }

        // Same theme as the app: its own brush. Otherwise the Fluent value of the other theme (the theme dictionaries of
        // XamlControlsResources cannot be read from code).
        var appTheme = Application.Current.RequestedTheme == ApplicationTheme.Light ? ElementTheme.Light : ElementTheme.Dark;
        if (s_theme != appTheme && FluentColors.TryGetValue((key, s_theme == ElementTheme.Light), out var color))
        {
            return new SolidColorBrush(color);
        }

        return (Brush)Application.Current.Resources[key];
    }

    // Fluent (Windows 11) values of the brushes the settings pages set in code, per theme (true = light).
    private static readonly Dictionary<(string Key, bool Light), Color> FluentColors = new()
    {
        [("TextFillColorSecondaryBrush", true)] = Color.FromArgb(0x9E, 0, 0, 0),
        [("TextFillColorSecondaryBrush", false)] = Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF),
        [("CardBackgroundFillColorDefaultBrush", true)] = Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF),
        [("CardBackgroundFillColorDefaultBrush", false)] = Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF),
        [("CardStrokeColorDefaultBrush", true)] = Color.FromArgb(0x0F, 0, 0, 0),
        [("CardStrokeColorDefaultBrush", false)] = Color.FromArgb(0x19, 0, 0, 0),
        [("SystemFillColorCriticalBrush", true)] = Color.FromArgb(0xFF, 0xC4, 0x2B, 0x1C),
        [("SystemFillColorCriticalBrush", false)] = Color.FromArgb(0xFF, 0xFF, 0x99, 0xA4),
        [("ApplicationPageBackgroundThemeBrush", true)] = Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3),
        [("ApplicationPageBackgroundThemeBrush", false)] = Color.FromArgb(0xFF, 0x20, 0x20, 0x20),
        [("AccentFillColorDefaultBrush", true)] = Color.FromArgb(0xFF, 0x00, 0x5F, 0xB8),
        [("AccentFillColorDefaultBrush", false)] = Color.FromArgb(0xFF, 0x60, 0xCD, 0xFF),
    };

    private void InitializeLook()
    {
        var settings = App.Services.GetRequiredService<SettingsService>();
        var themes = App.Services.GetRequiredService<ThemeService>();
        EventHandler<SettingsChangedEventArgs> onSettings = (_, e) =>
        {
            if (e.Previous.Appearance != e.Current.Appearance)
            {
                DispatcherQueue.TryEnqueue(ApplyLook);
            }
        };
        EventHandler onTheme = (_, _) => DispatcherQueue.TryEnqueue(ApplyLook);
        settings.Changed += onSettings;
        themes.Changed += onTheme;
        Closed += (_, _) =>
        {
            settings.Changed -= onSettings;
            themes.Changed -= onTheme;
        };
        ApplyLook();
    }

    /// <summary>Called when the Windows high-contrast setting changes, so the window drops or restores its colors.</summary>
    internal void RefreshLook()
    {
        _lookKey = null;
        _themeKey = null; // e.g. the Windows theme changed while the window was hidden
        ApplyLookNow();
    }

    private DispatcherQueueTimer? _fadeTimer;

    /// <summary>
    /// Applies the look. While the window is on screen the page fades out, the new look goes in while it is hidden and
    /// it fades back, so the switch is not a flash (no fade with "Reduce motion" or Windows animations off). Only the
    /// page fades, not the whole NavigationView: fading the NavigationView while the combo box that made the change
    /// was closing made Windows end the app (stowed E_ACCESSDENIED in CoreMessagingXP, 0xc000027b).
    /// </summary>
    private void ApplyLook()
    {
        // Most Appearance options are the island's (shadow, bounce, border, opacity…): while one of their sliders moves
        // the window's own look does not change, and fading on every step blanked the page until the slider was let go.
        if (_look is not null && LookKey() == _lookKey)
        {
            return;
        }

        var reduceMotion = App.Services.GetRequiredService<SettingsService>().Current.Animation.ReduceMotion || SystemAccessibility.AnimationsOff;
        if (_look is null || IsHidden || reduceMotion || Nav.Content is not UIElement page)
        {
            ApplyLookNow();
            return;
        }

        _fading = page;
        page.OpacityTransition ??= new ScalarTransition { Duration = TimeSpan.FromMilliseconds(140) };
        page.Opacity = 0;
        _fadeTimer ??= DispatcherQueue.CreateTimer();
        _fadeTimer.IsRepeating = false;
        _fadeTimer.Interval = TimeSpan.FromMilliseconds(150);
        _fadeTimer.Tick -= OnFadedOut;
        _fadeTimer.Tick += OnFadedOut;
        _fadeTimer.Start();
    }

    private UIElement? _fading;

    private void OnFadedOut(DispatcherQueueTimer sender, object args)
    {
        ApplyLookNow(); // may put a new page in (style, accent or compact changed): it starts visible
        if (_fading is not null)
        {
            _fading.Opacity = 1;
            _fading = null;
        }
    }

    /// <summary>Everything the window's look depends on; equal keys look the same.</summary>
    private static string LookKey() => Resolve().Key;

    private static (SettingsWindowLook Look, IslandTheme Theme, bool HighContrast, bool Island, ThemeColor? Accent, string Key) Resolve()
    {
        var look = App.Services.GetRequiredService<SettingsService>().Current.Appearance.SettingsWindow;
        var theme = App.Services.GetRequiredService<ThemeService>().Effective;
        var highContrast = SystemAccessibility.HighContrast; // the system colors win (spec §47)
        var island = look.Style == SettingsWindowStyle.Island && !highContrast;
        var accent = (island || look.IslandAccent) && !highContrast ? theme.AccentColor : (ThemeColor?)null;
        return (look, theme, highContrast, island, accent, $"{look}|{highContrast}|{(island ? theme.Background : null)}|{accent}");
    }

    private void ApplyLookNow()
    {
        var (look, theme, highContrast, island, accent, key) = Resolve();
        if (key == _lookKey)
        {
            return;
        }

        _look = look;
        _lookKey = key;

        // Background: the island color, a Windows 11 material, or the plain page color. The material is only
        // recreated when it changes (a new menu or accent keeps it).
        var backdrop = island || highContrast ? (SettingsWindowBackdrop?)null : look.Backdrop;
        if (!_backdropApplied || backdrop != _backdropKind)
        {
            _backdropKind = backdrop;
            _backdropApplied = true;
            SystemBackdrop = backdrop is { } kind ? Backdrop(kind) : null;
        }

        var requested = highContrast ? ElementTheme.Default : look.Style switch
        {
            SettingsWindowStyle.Light => ElementTheme.Light,
            SettingsWindowStyle.Dark => ElementTheme.Dark,
            SettingsWindowStyle.Island => theme.IsLight ? ElementTheme.Light : ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        // Colors: only when the style, accent or high contrast changed (a new background or menu does not need it).
        var themeKey = $"{requested}|{highContrast}|{accent}";
        if (themeKey != _themeKey)
        {
            _themeKey = themeKey;
            s_overrides = AccentResources(accent);
            RootGrid.Resources = s_overrides;
            // Switching the theme away and back makes every {ThemeResource} look the new dictionaries up.
            RootGrid.RequestedTheme = requested == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
            RootGrid.RequestedTheme = requested;
        }

        Nav.PaneDisplayMode = look.Navigation switch
        {
            SettingsWindowNavigation.Top => NavigationViewPaneDisplayMode.Top,
            SettingsWindowNavigation.Icons => NavigationViewPaneDisplayMode.LeftCompact,
            _ => NavigationViewPaneDisplayMode.Left,
        };
        Nav.IsPaneToggleButtonVisible = look.Navigation == SettingsWindowNavigation.Icons;
        // ActualTheme is not resolved until the window is shown: work it out the same way.
        s_theme = requested != ElementTheme.Default ? requested
            : RootGrid.IsLoaded && RootGrid.ActualTheme != ElementTheme.Default ? RootGrid.ActualTheme
            : Application.Current.RequestedTheme == ApplicationTheme.Light ? ElementTheme.Light : ElementTheme.Dark;
        UpdateCaptionButtons();
        RootGrid.Background = island
            ? new SolidColorBrush(ToColor(theme.BackgroundColor.WithAlpha(255)))
            : SystemBackdrop is null ? ThemeBrush("ApplicationPageBackgroundThemeBrush") : null;
        // Pages read colors and spacing when built: rebuild only when those changed (menu or material don't).
        var pageKey = $"{s_theme}|{accent}|{look.Compact}";
        if (_pageKey is not null && pageKey != _pageKey)
        {
            RebuildPage();
        }

        _pageKey = pageKey;
    }

    private void RebuildPage()
    {
        if (!IsHidden && Nav.SelectedItem is NavigationViewItem { Tag: Section current } && Nav.Content is not null)
        {
            Show(current, keepScroll: true);
        }
    }

    private static SystemBackdrop? Backdrop(SettingsWindowBackdrop kind)
    {
        switch (kind)
        {
            case SettingsWindowBackdrop.Mica or SettingsWindowBackdrop.MicaAlt when MicaController.IsSupported():
                var mica = kind == SettingsWindowBackdrop.MicaAlt ? MicaKind.BaseAlt : MicaKind.Base;
                return new AlwaysActiveBackdrop(() => new MicaController { Kind = mica });
            case SettingsWindowBackdrop.Solid:
                return null;
            default:
                // Acrylic, or Mica on Windows 10.
                return DesktopAcrylicController.IsSupported() ? new AlwaysActiveBackdrop(() => new DesktopAcrylicController()) : null;
        }
    }

    /// <summary>The island accent for the Fluent controls, readable on light and dark pages.</summary>
    private static ResourceDictionary AccentResources(ThemeColor? accent)
    {
        var resources = new ResourceDictionary();
        if (accent is not { } a)
        {
            return resources;
        }

        var fill = Color.FromArgb(255, a.R, a.G, a.B);
        var onAccent = a.Luminance > 0.55 ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 255, 255, 255);
        foreach (var (name, dark) in new[] { ("Light", false), ("Dark", true) })
        {
            var dictionary = new ResourceDictionary();
            Set(dictionary, AccentFill, fill);
            Set(dictionary, AccentFillHover, Color.FromArgb(230, a.R, a.G, a.B));
            Set(dictionary, AccentFillPressed, Color.FromArgb(204, a.R, a.G, a.B));
            // Accent text: lighter on dark pages, darker on light ones, so links stay readable.
            Set(dictionary, AccentText, dark ? Mix(fill, 255, 0.35) : Mix(fill, 0, 0.3));
            Set(dictionary, OnAccent, onAccent);
            dictionary["SystemAccentColor"] = fill;
            resources.ThemeDictionaries[name] = dictionary;
        }

        return resources;
    }

    private static void Set(ResourceDictionary dictionary, string[] keys, Color color)
    {
        foreach (var key in keys)
        {
            dictionary[key] = new SolidColorBrush(color);
        }
    }

    private static Color Mix(Color c, byte toward, double amount) => Color.FromArgb(
        255,
        (byte)Math.Round(c.R + ((toward - c.R) * amount)),
        (byte)Math.Round(c.G + ((toward - c.G) * amount)),
        (byte)Math.Round(c.B + ((toward - c.B) * amount)));

    private static Color ToColor(ThemeColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    /// <summary>The title bar is drawn by the app (ExtendsContentIntoTitleBar): its buttons follow the page theme.</summary>
    private bool? _captionDark;

    /// <summary>Caption button colors follow the page theme; they are only set again when that theme changes.</summary>
    private void UpdateCaptionButtons()
    {
        var dark = s_theme == ElementTheme.Dark;
        if (_captionDark == dark)
        {
            return;
        }

        _captionDark = dark;
        var bar = AppWindow.TitleBar;
        bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonForegroundColor = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        bar.ButtonHoverForegroundColor = bar.ButtonForegroundColor;
        bar.ButtonHoverBackgroundColor = dark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0);
        bar.ButtonPressedBackgroundColor = dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0);
        bar.ButtonInactiveForegroundColor = dark ? Color.FromArgb(140, 255, 255, 255) : Color.FromArgb(140, 0, 0, 0);
    }
}

/// <summary>
/// A Windows 11 material that keeps its look when the window loses focus. The built-in MicaBackdrop and
/// DesktopAcrylicBackdrop switch to their "inactive" fallback then (acrylic turned into a plain color, Mica Alt into
/// Mica), which looked like the chosen background was lost.
/// </summary>
internal sealed partial class AlwaysActiveBackdrop(Func<ISystemBackdropControllerWithTargets> create) : SystemBackdrop
{
    private ISystemBackdropControllerWithTargets? _controller;
    private SystemBackdropConfiguration? _configuration;

    protected override void OnTargetConnected(Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        _configuration = new SystemBackdropConfiguration { IsInputActive = true };
        Follow(GetDefaultSystemBackdropConfiguration(connectedTarget, xamlRoot));
        _controller = create();
        _controller.AddSystemBackdropTarget(connectedTarget);
        _controller.SetSystemBackdropConfiguration(_configuration);
    }

    protected override void OnTargetDisconnected(Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);
        if (_controller is not null)
        {
            _controller.RemoveSystemBackdropTarget(disconnectedTarget);
            (_controller as IDisposable)?.Dispose();
            _controller = null;
        }

        _configuration = null;
    }

    /// <summary>Light/dark and high contrast follow the window as usual; only "is active" stays on.</summary>
    protected override void OnDefaultSystemBackdropConfigurationChanged(Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        // No base call: the base applies the default configuration to the default controller, which this backdrop
        // does not use, and throws ArgumentException ("target") for a target it does not know.
        // GetDefaultSystemBackdropConfiguration throws the same for this target, so the theme comes from the content.
        if (_configuration is null)
        {
            return;
        }

        try
        {
            Follow(GetDefaultSystemBackdropConfiguration(target, xamlRoot));
        }
        catch (ArgumentException)
        {
            _configuration.Theme = (xamlRoot?.Content as FrameworkElement)?.ActualTheme switch
            {
                ElementTheme.Light => SystemBackdropTheme.Light,
                ElementTheme.Dark => SystemBackdropTheme.Dark,
                _ => SystemBackdropTheme.Default,
            };
            _configuration.IsInputActive = true;
        }
    }

    private void Follow(SystemBackdropConfiguration defaults)
    {
        if (_configuration is null)
        {
            return;
        }

        _configuration.Theme = defaults.Theme;
        _configuration.IsHighContrast = defaults.IsHighContrast;
        _configuration.HighContrastBackgroundColor = defaults.HighContrastBackgroundColor;
        _configuration.IsInputActive = true;
    }
}
