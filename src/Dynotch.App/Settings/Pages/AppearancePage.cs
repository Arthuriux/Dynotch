using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Dynotch.Core.Themes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using Windows.UI;

namespace Dynotch.App.Settings.Pages;

/// <summary>
/// Appearance (spec §34–36): theme gallery, live theme editor (preview on the real island, save/discard,
/// export/import, restore default, delete) and animation options.
/// </summary>
public sealed class AppearancePage : SettingsPageBase
{
    private readonly ThemeService _themes;
    private readonly InfoBar _status = new() { IsOpen = false, IsClosable = true, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border _preview = new() { CornerRadius = new CornerRadius(26), Width = 340, Height = 92, HorizontalAlignment = HorizontalAlignment.Left };
    private IslandTheme _draft;

    public AppearancePage() : base("Section_Appearance")
    {
        _themes = App.Services.GetRequiredService<ThemeService>();
        _draft = _themes.Active;

        Header("Theme_Header");
        Add(BuildGallery());

        Header("Theme_Editor");
        Paragraph(Loc.Get("Theme_EditorHint"));
        Add(_preview);
        UpdatePreview();
        Card("Island_Preview", PreviewButtons(), "Theme_Preview_Desc");

        var name = new TextBox { Text = _draft.BuiltIn ? _draft.Name + " +" : _draft.Name, Width = 240, MaxLength = IslandTheme.MaxNameLength };
        name.TextChanged += (_, _) => _draft = _draft with { Name = name.Text };
        Card("Theme_Name", name);

        Card("Theme_Background", ColorButton(_draft.Background, alpha: false, c => Edit(t => t with { Background = c })));
        Card("Theme_Transparency", SliderFor(0.4, 1, 0.01, _draft.BackgroundOpacity, v => EditLive(t => t with { BackgroundOpacity = v }), "0.00"), "Theme_Transparency_Desc");
        Card("Theme_Border", ColorButton(_draft.Border, alpha: true, c => Edit(t => t with { Border = c })));
        Card("Theme_BorderThickness", SliderFor(0, 4, 0.5, _draft.BorderThickness, v => EditLive(t => t with { BorderThickness = v }), "0.0"));
        Card("Theme_Accent", ColorButton(_draft.Accent, alpha: false, c => Edit(t => t with { Accent = c })));
        Card("Theme_Text", ColorButton(_draft.Text, alpha: true, c => Edit(t => t with { Text = c })));
        Card("Theme_Shadow", ColorButton(_draft.ShadowColor, alpha: false, c => Edit(t => t with { ShadowColor = c })));
        Card("Theme_ShadowIntensity", SliderFor(0, 1, 0.05, _draft.ShadowIntensity, v => EditLive(t => t with { ShadowIntensity = v }), "0.00"));
        Card("Theme_ShadowSize", SliderFor(0, 12, 1, _draft.ShadowSize, v => EditLive(t => t with { ShadowSize = v })));
        Card("Theme_Bounce", SliderFor(0.5, 1, 0.02, _draft.Bounce, v => EditLive(t => t with { Bounce = v }), "0.00"), "Theme_Bounce_Desc");
        Card("Theme_Font", Combo(IslandTheme.Fonts.Select(f => (f, f)), _draft.FontFamily, f => Edit(t => t with { FontFamily = f })));

        // Two short rows (edit / file) instead of one long row in a horizontal scroller, whose scroll bar sat over the buttons.
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
        var files = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        var save = ActionButton("Theme_Save", () => _ = SaveAsync());
        save.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        actions.Children.Add(save);
        actions.Children.Add(ActionButton("Theme_Discard", () =>
        {
            _themes.EndPreview();
            RequestReload();
        }));
        files.Children.Add(ActionButton("Theme_Export", () => _ = ExportAsync()));
        files.Children.Add(ActionButton("Theme_Import", () => _ = ImportAsync()));
        actions.Children.Add(ActionButton("Theme_Restore", () =>
        {
            _themes.RestoreDefault();
            RequestReload();
        }));
        if (!_themes.Active.BuiltIn)
        {
            actions.Children.Add(ActionButton("Theme_Delete", () => _ = DeleteAsync()));
        }

        Add(actions);
        Add(files);
        Add(_status);

        // Animations (spec §4, §47).
        var a = Current.Animation;
        Header("Appearance_Animations");
        Card("Appearance_ReduceMotion", Toggle(a.ReduceMotion,
            on => Update(s => s with { Animation = s.Animation with { ReduceMotion = on } })), "Appearance_ReduceMotion_Desc");
        Card("Appearance_Speed", SliderFor(0.5, 2, 0.05, a.Speed,
            v => Update(s => s with { Animation = s.Animation with { Speed = v } }), "0.00×"));

        // The settings window itself.
        var look = Current.Appearance.SettingsWindow;
        Header("SettingsLook_Header");
        Paragraph(Loc.Get("SettingsLook_Intro"));
        Card("SettingsLook_Style", Combo(
            Enum.GetValues<SettingsWindowStyle>().Select(v => (v, Loc.Get($"SettingsLook_Style_{v}"))),
            look.Style,
            v => UpdateLook(l => l with { Style = v })), "SettingsLook_Style_Desc");
        Card("SettingsLook_Backdrop", Combo(
            Enum.GetValues<SettingsWindowBackdrop>().Select(v => (v, Loc.Get($"SettingsLook_Backdrop_{v}"))),
            look.Backdrop,
            v => UpdateLook(l => l with { Backdrop = v })), "SettingsLook_Backdrop_Desc");
        Card("SettingsLook_Navigation", Combo(
            Enum.GetValues<SettingsWindowNavigation>().Select(v => (v, Loc.Get($"SettingsLook_Navigation_{v}"))),
            look.Navigation,
            v => UpdateLook(l => l with { Navigation = v })));
        Card("SettingsLook_Accent", Toggle(look.IslandAccent, on => UpdateLook(l => l with { IslandAccent = on })), "SettingsLook_Accent_Desc");
        Card("SettingsLook_Compact", Toggle(look.Compact, on => UpdateLook(l => l with { Compact = on })), "SettingsLook_Compact_Desc");

        // Leaving the page without saving drops the live preview.
        Unloaded += (_, _) => _themes.EndPreview();
    }

    private void UpdateLook(Func<SettingsWindowLook, SettingsWindowLook> change) =>
        Update(s => s with { Appearance = s.Appearance with { SettingsWindow = change(s.Appearance.SettingsWindow) } });

    // ------------------------------------------------------------------ gallery

    private VariableSizedWrapGrid BuildGallery()
    {
        var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 150, ItemHeight = 112 };
        var activeId = _themes.Active.Id;
        foreach (var theme in _themes.All)
        {
            grid.Children.Add(Swatch(theme, theme.Id == activeId));
        }

        return grid;
    }

    private Button Swatch(IslandTheme theme, bool active)
    {
        var capsule = BuildCapsule(theme, 120, 40, compact: true);
        var label = new TextBlock { Text = theme.Name, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 128 };
        var content = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Children = { capsule, label } };
        var button = new Button
        {
            Content = content,
            Width = 142,
            Height = 104,
            Padding = new Thickness(6),
            BorderThickness = new Thickness(active ? 2 : 1),
            BorderBrush = active ? SettingsWindow.ThemeBrush("AccentFillColorDefaultBrush") : SettingsWindow.ThemeBrush("CardStrokeColorDefaultBrush"),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, theme.Name);
        button.Click += (_, _) =>
        {
            _themes.Activate(theme.Id);
            RequestReload();
        };
        return button;
    }

    /// <summary>A small island drawn with a theme's colors (gallery and live preview).</summary>
    private static Border BuildCapsule(IslandTheme theme, double width, double height, bool compact)
    {
        var bg = theme.BackgroundColor.WithOpacity(theme.BackgroundOpacity);
        var text = new SolidColorBrush(ToColor(theme.TextColor));
        var secondary = new SolidColorBrush(ToColor(theme.SecondaryTextColor));
        var accent = new SolidColorBrush(ToColor(theme.AccentColor));
        var font = new FontFamily(theme.FontFamily);

        UIElement inner;
        if (compact)
        {
            inner = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 8, Height = 8, Fill = accent, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = "12:30", Foreground = text, FontFamily = font, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                },
            };
        }
        else
        {
            var grid = new Grid { ColumnSpacing = 14, Padding = new Thickness(18, 10, 18, 10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(new TextBlock { Text = "12:30", FontSize = 30, FontWeight = Microsoft.UI.Text.FontWeights.SemiLight, Foreground = text, FontFamily = font, VerticalAlignment = VerticalAlignment.Center });
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
            info.Children.Add(new TextBlock { Text = Loc.Get("Theme_PreviewTitle"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = text, FontFamily = font });
            info.Children.Add(new TextBlock { Text = Loc.Get("Theme_PreviewSubtitle"), FontSize = 12, Foreground = secondary, FontFamily = font });
            info.Children.Add(new ProgressBar { Value = 60, Maximum = 100, Margin = new Thickness(0, 6, 0, 0), Foreground = accent, Background = new SolidColorBrush(ToColor(theme.ButtonColor)) });
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);
            inner = grid;
        }

        return new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(height / 2),
            Background = new SolidColorBrush(ToColor(bg)),
            BorderBrush = new SolidColorBrush(ToColor(theme.BorderColor)),
            BorderThickness = new Thickness(theme.BorderThickness),
            Child = inner,
        };
    }

    // ------------------------------------------------------------------ editor

    /// <summary>
    /// Any edit is live on the island, which also opens for a moment in the shape being previewed (the one chosen with
    /// the preview buttons, expanded otherwise) so the change is seen on it, not only in the sample.
    /// </summary>
    private void Edit(Func<IslandTheme, IslandTheme> change)
    {
        _draft = change(_draft).Normalize();
        _themes.Preview(_draft);
        UpdatePreview();
        PreviewIsland(CurrentPreview);
    }

    private void EditLive(Func<IslandTheme, IslandTheme> change) => Edit(change);

    private void UpdatePreview()
    {
        var capsule = BuildCapsule(_draft, 340, 92, compact: false);
        capsule.CornerRadius = new CornerRadius(Math.Min(Current.Island.CornerRadius, 46));
        _preview.Child = capsule;
    }

    internal static Button ColorButton(string value, bool alpha, Action<string> changed)
    {
        var color = ToColor(ThemeColor.Parse(value, default));
        var swatch = new Border
        {
            Width = 36,
            Height = 20,
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(color),
            BorderBrush = SettingsWindow.ThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
        };
        var label = new TextBlock { Text = ThemeColor.Parse(value, default).ToString(), VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Consolas") };
        var picker = new ColorPicker
        {
            Color = color,
            IsAlphaEnabled = alpha,
            IsMoreButtonVisible = true,
            ColorSpectrumShape = ColorSpectrumShape.Ring,
        };
        picker.ColorChanged += (_, e) =>
        {
            var c = e.NewColor;
            var text = new ThemeColor(alpha ? c.A : (byte)255, c.R, c.G, c.B).ToString();
            swatch.Background = new SolidColorBrush(c);
            label.Text = text;
            changed(text);
        };

        return new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { swatch, label } },
            Flyout = new Flyout { Content = picker, Placement = FlyoutPlacementMode.Left },
        };
    }

    private static Color ToColor(ThemeColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    // ------------------------------------------------------------------ actions

    private async Task SaveAsync()
    {
        try
        {
            await _themes.SaveAsync(_draft);
            RequestReload();
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Save theme");
        }
    }

    private async Task DeleteAsync()
    {
        await _themes.DeleteAsync(_themes.Active.Id);
        RequestReload();
    }

    private nint OwnerHwnd => XamlRoot?.ContentIslandEnvironment?.AppWindowId is { } id ? Microsoft.UI.Win32Interop.GetWindowFromWindowId(id) : 0;

    private async Task ExportAsync()
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = $"dynotch-tema-{_draft.Name}" };
            picker.FileTypeChoices.Add("JSON", [".json"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, OwnerHwnd);
            if (await picker.PickSaveFileAsync() is { } file)
            {
                await File.WriteAllTextAsync(file.Path, ThemeService.Serialize(_draft with { BuiltIn = false }));
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Export theme");
        }
    }

    private async Task ImportAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, OwnerHwnd);
            if (await picker.PickSingleFileAsync() is not { } file)
            {
                return;
            }

            var json = new FileInfo(file.Path).Length < 64 * 1024 ? await File.ReadAllTextAsync(file.Path) : null;
            if (json is not null && await _themes.ImportAsync(json) is not null)
            {
                RequestReload();
                return;
            }

            _status.Severity = InfoBarSeverity.Error;
            _status.Message = Loc.Get("Theme_ImportFailed");
            _status.IsOpen = true;
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Import theme");
        }
    }
}
