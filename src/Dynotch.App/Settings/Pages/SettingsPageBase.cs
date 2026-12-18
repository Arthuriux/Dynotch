using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Settings.Pages;

/// <summary>
/// Base for settings pages. Pages are composed in code from a few Fluent "card" building blocks so every
/// section looks consistent and all strings come from localization resources.
/// </summary>
public abstract class SettingsPageBase : UserControl
{
    // Left-aligned next to the navigation, like Windows Settings: with Stretch + MaxWidth a maximized window centred the
    // column and left a wide empty gap on its left.
    private readonly StackPanel _body = new() { Spacing = 4, Margin = new Thickness(36, 20, 36, 36), MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Left };

    protected SettingsPageBase(string titleKey)
    {
        Settings = App.Services.GetRequiredService<SettingsService>();
        Compact = Current.Appearance.SettingsWindow.Compact;
        if (Compact)
        {
            _body.Spacing = 1;
            _body.Margin = new Thickness(20, 8, 20, 20);
        }

        _body.Children.Add(new TextBlock
        {
            Text = Loc.Get(titleKey),
            Style = (Style)Application.Current.Resources[Compact ? "SubtitleTextBlockStyle" : "TitleTextBlockStyle"],
            Margin = new Thickness(0, 0, 0, Compact ? 6 : 12),
        });
        Content = _scroller = new ScrollViewer { Content = _body, HorizontalScrollMode = ScrollMode.Disabled };
        // Left alignment alone would size the column to its content: give it the page's width, up to the maximum.
        _scroller.SizeChanged += (_, e) =>
            _body.Width = Math.Max(0, Math.Min(_body.MaxWidth, e.NewSize.Width - _body.Margin.Left - _body.Margin.Right));
    }

    private readonly ScrollViewer _scroller;

    /// <summary>How far the page is scrolled (kept when the window rebuilds the page for a new look).</summary>
    internal double ScrollOffset => _scroller.VerticalOffset;

    /// <summary>Scrolls to <paramref name="offset"/> once the page has its size.</summary>
    internal void RestoreScroll(double offset)
    {
        if (offset <= 0)
        {
            return;
        }

        void Restore(object? sender, object e)
        {
            _scroller.LayoutUpdated -= Restore;
            _scroller.ChangeView(null, offset, null, disableAnimation: true);
        }

        _scroller.LayoutUpdated += Restore;
    }

    /// <summary>Asks the window to rebuild this page (after import/reset).</summary>
    public event EventHandler? ReloadRequested;

    protected SettingsService Settings { get; }

    protected AppSettings Current => Settings.Current;

    protected void RequestReload() => ReloadRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>How long a moved slider keeps the island previewed after its last step.</summary>
    protected static readonly TimeSpan PreviewLinger = TimeSpan.FromSeconds(2.5);

    /// <summary>How long a preview button keeps it.</summary>
    protected static readonly TimeSpan PreviewHold = TimeSpan.FromSeconds(6);

    /// <summary>Shows the island in <paramref name="presentation"/> for a moment, so a size or look change is seen live.</summary>
    /// <summary>Compacto / Expandido / Panel: shows the island that way for a few seconds.</summary>
    protected static StackPanel PreviewButtons()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var presentation in new[] { Dynotch.Core.Islands.IslandPresentation.Compact, Dynotch.Core.Islands.IslandPresentation.Expanded, Dynotch.Core.Islands.IslandPresentation.Panel })
        {
            var button = new Button { Content = Loc.Get($"Island_Preview_{presentation}") };
            button.Click += (_, _) => PreviewIsland(presentation, PreviewHold);
            row.Children.Add(button);
        }

        return row;
    }

    protected static void PreviewIsland(Dynotch.Core.Islands.IslandPresentation presentation, TimeSpan? duration = null) =>
        App.Services.GetRequiredService<Dynotch.Core.Islands.IslandInteractionController>().Preview(presentation, duration ?? PreviewLinger);

    /// <summary>The presentation being previewed now, or Expanded: for options that change every size alike.</summary>
    protected static Dynotch.Core.Islands.IslandPresentation CurrentPreview =>
        App.Services.GetRequiredService<Dynotch.Core.Islands.IslandInteractionController>().Previewing ?? Dynotch.Core.Islands.IslandPresentation.Expanded;

    protected void Update(Func<AppSettings, AppSettings> change)
    {
        try
        {
            Settings.Update(change);
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Settings update");
        }
    }

    /// <summary>
    /// Compact look (Configuración → Apariencia): lower cards, smaller titles, and card descriptions become tooltips,
    /// so about twice as many options fit on screen.
    /// </summary>
    protected bool Compact { get; }

    // Cards and headers by their title key, so the settings search can scroll to one and highlight it.
    private readonly Dictionary<string, FrameworkElement> _anchors = new(StringComparer.Ordinal);

    protected void Add(UIElement element) => _body.Children.Add(element);

    protected void Header(string key)
    {
        var header = new TextBlock
        {
            Text = Loc.Get(key),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            Margin = Compact ? new Thickness(1, 10, 0, 3) : new Thickness(1, 18, 0, 6),
        };
        _anchors.TryAdd(key, header);
        Add(header);
    }

    /// <summary>Scrolls to the card or header titled <paramref name="key"/> and flashes it (settings search).</summary>
    internal bool Reveal(string key)
    {
        if (!_anchors.TryGetValue(key, out var target))
        {
            return false;
        }

        void Go(object? sender, object e)
        {
            _scroller.LayoutUpdated -= Go;
            var top = target.TransformToVisual(_body).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            _scroller.ChangeView(null, Math.Max(0, top - 24), null);
            if (target is Border card)
            {
                var normal = card.BorderBrush;
                var normalThickness = card.BorderThickness;
                card.BorderBrush = SettingsWindow.ThemeBrush("AccentFillColorDefaultBrush");
                card.BorderThickness = new Thickness(2);
                var timer = DispatcherQueue.CreateTimer();
                timer.Interval = TimeSpan.FromSeconds(1.6);
                timer.IsRepeating = false;
                timer.Tick += (_, _) =>
                {
                    card.BorderBrush = normal;
                    card.BorderThickness = normalThickness;
                };
                timer.Start();
            }

            if (target is Control control)
            {
                control.Focus(FocusState.Programmatic);
            }
        }

        _scroller.LayoutUpdated += Go;
        _scroller.UpdateLayout();
        return true;
    }

    protected void Paragraph(string text) => Add(new TextBlock
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Foreground = SettingsWindow.ThemeBrush("TextFillColorSecondaryBrush"),
        Margin = new Thickness(1, 0, 0, 6),
    });

    /// <summary>A settings card: title (+ optional description) on the left, control on the right.</summary>
    protected Border Card(string titleKey, FrameworkElement? control, string? descriptionKey = null)
    {
        var compact = Compact;
        var grid = new Grid { ColumnSpacing = 16, MinHeight = compact ? 30 : 44 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = Loc.Get(titleKey), TextWrapping = TextWrapping.Wrap });
        if (descriptionKey is not null && compact)
        {
            // Compact: the description is a tooltip (and the screen-reader help text) instead of a second line.
            ToolTipService.SetToolTip(text, Loc.Get(descriptionKey));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(text, Loc.Get(descriptionKey));
        }
        else if (descriptionKey is not null)
        {
            text.Children.Add(new TextBlock
            {
                Text = Loc.Get(descriptionKey),
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                Foreground = SettingsWindow.ThemeBrush("TextFillColorSecondaryBrush"),
            });
        }

        grid.Children.Add(text);
        if (control is not null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            // Screen readers (spec §47): a slider or button in a card is announced with the card's title.
            if (string.IsNullOrEmpty(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(control)))
            {
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control, Loc.Get(titleKey));
            }

            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }

        var card = new Border
        {
            Child = grid,
            Padding = compact ? new Thickness(12, 2, 12, 2) : new Thickness(16, 10, 16, 10),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = SettingsWindow.ThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = SettingsWindow.ThemeBrush("CardStrokeColorDefaultBrush"),
        };
        _anchors.TryAdd(titleKey, card);
        Add(card);
        return card;
    }

    protected static ToggleSwitch Toggle(bool value, Action<bool> changed)
    {
        var t = new ToggleSwitch { IsOn = value, OnContent = null, OffContent = null, MinWidth = 0 };
        t.Toggled += (_, _) => changed(t.IsOn);
        return t;
    }

    protected static ComboBox Combo<T>(IEnumerable<(T Value, string Text)> options, T selected, Action<T> changed)
    {
        var combo = new ComboBox { MinWidth = 240 };
        var list = options.ToList();
        foreach (var (_, text) in list)
        {
            combo.Items.Add(text);
        }

        combo.SelectedIndex = Math.Max(0, list.FindIndex(o => EqualityComparer<T>.Default.Equals(o.Value, selected)));
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0)
            {
                changed(list[combo.SelectedIndex].Value);
            }
        };
        return combo;
    }

    protected static Slider SliderFor(double min, double max, double step, double value, Action<double> changed, string format = "0")
    {
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            StepFrequency = step,
            SmallChange = step,
            Value = Math.Clamp(value, min, max),
            Width = 240,
            ThumbToolTipValueConverter = new FormatConverter(format),
        };
        slider.ValueChanged += (_, e) => changed(e.NewValue);
        return slider;
    }

    protected static NumberBox Number(double min, double max, double step, double value, Action<double> changed)
    {
        var box = new NumberBox
        {
            Minimum = min,
            Maximum = max,
            SmallChange = step,
            LargeChange = step * 5,
            Value = value,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            Width = 160,
        };
        box.ValueChanged += (_, e) =>
        {
            if (!double.IsNaN(e.NewValue))
            {
                changed(e.NewValue);
            }
        };
        return box;
    }

    protected static Button ActionButton(string key, Action onClick)
    {
        var b = new Button { Content = Loc.Get(key) };
        b.Click += (_, _) => onClick();
        return b;
    }

    private sealed partial class FormatConverter(string format) : Microsoft.UI.Xaml.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) =>
            value is double d ? d.ToString(format, System.Globalization.CultureInfo.CurrentCulture) : value?.ToString() ?? string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
    }
}
