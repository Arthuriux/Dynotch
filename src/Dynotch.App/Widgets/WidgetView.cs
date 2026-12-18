using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dynotch.App.Widgets;

/// <summary>Shared services for widget views.</summary>
public sealed record WidgetContext(TimeProvider Time, DispatcherQueue Dispatcher, FontFamily IconFont, Func<string, Brush> Brush)
{
    public Brush Primary => Brush("IslandPrimaryText");
    public Brush Secondary => Brush("IslandSecondaryText");
    public Brush Accent => Brush("IslandAccentBrush");
    public Brush Surface => Brush("IslandSurfaceBrush");
}

/// <summary>
/// A widget (spec §39). Built-in widgets derive from <see cref="WidgetView"/>; a new one is described by a
/// <see cref="Dynotch.Core.Widgets.WidgetDescriptor"/> and registered with <see cref="WidgetFactory.Register"/>.
/// </summary>
public interface IWidget : IDisposable
{
    /// <summary>The element placed in the widget cell.</summary>
    FrameworkElement View { get; }

    bool IsActive { get; }

    /// <summary>Widgets only work while visible (spec §48).</summary>
    void SetActive(bool active);

    /// <summary>Redraws from current data.</summary>
    void Refresh();
}

/// <summary>
/// Base class for widget views. Content is designed at a nominal size and scaled into its cell by a Viewbox.
/// A widget only does work while <see cref="IsActive"/> (visible page of its carousel, panel on screen).
/// </summary>
public abstract class WidgetView : IWidget
{
    public const double NominalWidth = 200;
    public const double NominalHeight = 130;

    // Theme brushes (recolored in place when the theme changes).
    protected Brush Primary => Context.Primary;
    protected Brush Secondary => Context.Secondary;
    protected Brush Accent => Context.Accent;

    private readonly Grid _content = new() { Width = NominalWidth, Height = NominalHeight };

    /// <summary>Largest zoom on the nominal design: past it a big panel showed giant text and icons.</summary>
    public const double MaxScale = 1.5;

    protected WidgetView(WidgetContext context)
    {
        Context = context;
        var box = new Viewbox { Stretch = Stretch.Uniform, Child = _content, MaxHeight = NominalHeight * MaxScale };
        var host = new Grid { Children = { box } };
        // The design keeps its height and widens to the cell's shape (up to twice as wide), so a short, wide cell
        // isn't a small box with empty sides, and the zoom is capped so a tall panel doesn't blow the widget up.
        host.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Height <= 0 || e.NewSize.Width <= 0)
            {
                return;
            }

            var scale = Math.Min(e.NewSize.Height / NominalHeight, MaxScale);
            _content.Width = Math.Clamp(e.NewSize.Width / scale, NominalWidth, NominalWidth * 2);
        };
        View = host;
    }

    protected WidgetContext Context { get; }

    protected Grid Content => _content;

    public FrameworkElement View { get; }

    public bool IsActive { get; private set; }

    public void SetActive(bool active)
    {
        if (active == IsActive)
        {
            return;
        }

        IsActive = active;
        if (active)
        {
            Refresh();
            OnActivated();
        }
        else
        {
            OnDeactivated();
        }
    }

    /// <summary>Redraws from current data.</summary>
    public abstract void Refresh();

    /// <summary>Start timers / subscriptions.</summary>
    protected virtual void OnActivated()
    {
    }

    /// <summary>Stop all work.</summary>
    protected virtual void OnDeactivated()
    {
    }

    public virtual void Dispose() => SetActive(false);

    protected TextBlock Text(double size, Brush brush, bool semibold = false) => new()
    {
        FontSize = size,
        Foreground = brush,
        FontWeight = semibold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        MaxLines = 1,
    };

    /// <summary>A one-shot dispatcher timer (re-armed by the caller).</summary>
    protected DispatcherQueueTimer CreateTimer(Action onTick)
    {
        var timer = Context.Dispatcher.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            try
            {
                if (IsActive)
                {
                    onTick();
                }
            }
            catch (Exception ex)
            {
                App.LogUnexpected(ex, $"Widget {GetType().Name}");
            }
        };
        return timer;
    }

    /// <summary>Time until the next minute boundary (+ a few ms).</summary>
    protected TimeSpan UntilNextMinute()
    {
        var now = Context.Time.GetLocalNow();
        return TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond - 30);
    }
}

/// <summary>Shown instead of a widget that failed to build (spec §50: one widget never breaks the rest).</summary>
public sealed class ErrorWidgetView : WidgetView
{
    public ErrorWidgetView(WidgetContext context) : base(context)
    {
        var stack = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new TextBlock { Text = "", FontFamily = context.IconFont, FontSize = 22, Foreground = Secondary, HorizontalAlignment = HorizontalAlignment.Center });
        var message = Text(12, Secondary);
        message.Text = Dynotch.Core.Localization.Loc.Get("Widget_Error");
        message.TextWrapping = TextWrapping.Wrap;
        message.MaxLines = 2;
        message.TextAlignment = TextAlignment.Center;
        stack.Children.Add(message);
        Content.Children.Add(stack);
    }

    public override void Refresh()
    {
    }
}
