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
    private readonly StackPanel _body = new() { Spacing = 4, Margin = new Thickness(36, 20, 36, 36), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Stretch };

    protected SettingsPageBase(string titleKey)
    {
        Settings = App.Services.GetRequiredService<SettingsService>();
        if (Current.Appearance.SettingsWindow.Compact)
        {
            _body.Spacing = 2;
            _body.Margin = new Thickness(24, 12, 24, 24);
        }

        _body.Children.Add(new TextBlock
        {
            Text = Loc.Get(titleKey),
            Style = (Style)Application.Current.Resources["TitleTextBlockStyle"],
            Margin = new Thickness(0, 0, 0, 12),
        });
        Content = new ScrollViewer { Content = _body, HorizontalScrollMode = ScrollMode.Disabled };
    }

    /// <summary>Asks the window to rebuild this page (after import/reset).</summary>
    public event EventHandler? ReloadRequested;

    protected SettingsService Settings { get; }

    protected AppSettings Current => Settings.Current;

    protected void RequestReload() => ReloadRequested?.Invoke(this, EventArgs.Empty);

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

    protected void Add(UIElement element) => _body.Children.Add(element);

    protected void Header(string key) => Add(new TextBlock
    {
        Text = Loc.Get(key),
        Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        Margin = new Thickness(1, 18, 0, 6),
    });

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
        var compact = Current.Appearance.SettingsWindow.Compact;
        var grid = new Grid { ColumnSpacing = 16, MinHeight = compact ? 34 : 44 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = Loc.Get(titleKey), TextWrapping = TextWrapping.Wrap });
        if (descriptionKey is not null)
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
            Padding = compact ? new Thickness(12, 4, 12, 4) : new Thickness(16, 10, 16, 10),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = SettingsWindow.ThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = SettingsWindow.ThemeBrush("CardStrokeColorDefaultBrush"),
        };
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
