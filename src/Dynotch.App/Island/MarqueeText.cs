using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Dynotch.App.Island;

/// <summary>
/// Single-line text that is aligned (e.g. centered) when it fits and scrolls horizontally in a seamless loop when it
/// does not. The scroll runs on the compositor (no per-frame CPU) and stops when disabled (hidden view, reduced motion),
/// falling back to an ellipsis.
/// </summary>
public sealed partial class MarqueeText : Grid
{
    /// <summary>Scroll speed in DIP per second.</summary>
    private const double Speed = 32;

    /// <summary>Pause at the start of each loop.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1.8);

    /// <summary>Space between the end of the text and its repeated copy.</summary>
    private const double Gap = 40;

    private readonly Canvas _canvas = new();
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Spacing = Gap };
    private readonly TextBlock _primary = new() { TextWrapping = TextWrapping.NoWrap, MaxLines = 1 };
    private readonly TextBlock _copy = new() { TextWrapping = TextWrapping.NoWrap, MaxLines = 1, Visibility = Visibility.Collapsed };
    private readonly RectangleGeometry _clip = new();

    private string _text = string.Empty;
    private HorizontalAlignment _fitAlignment = HorizontalAlignment.Center;
    private bool _animationEnabled = true;
    private double _scrollDistance = -1;
    private bool _isScrolling;

    public MarqueeText()
    {
        _strip.Children.Add(_primary);
        _strip.Children.Add(_copy);
        _canvas.Children.Add(_strip);
        Children.Add(_canvas);
        Clip = _clip;
        ElementCompositionPreview.SetIsTranslationEnabled(_strip, true);
        SizeChanged += (_, _) => Update();
    }

    public string Text
    {
        get => _text;
        set
        {
            value ??= string.Empty;
            if (value == _text)
            {
                return; // refreshed every second: no restart when unchanged
            }

            _text = value;
            _primary.Text = value;
            _copy.Text = value;
            _scrollDistance = -1; // force a restart from the beginning for the new text
            Update();
        }
    }

    public double FontSize
    {
        get => _primary.FontSize;
        set
        {
            _primary.FontSize = value;
            _copy.FontSize = value;
            Update();
        }
    }

    public bool IsSemiBold
    {
        get => _primary.FontWeight.Weight >= FontWeights.SemiBold.Weight;
        set
        {
            var weight = value ? FontWeights.SemiBold : FontWeights.Normal;
            _primary.FontWeight = weight;
            _copy.FontWeight = weight;
            Update();
        }
    }

    public Brush? Foreground
    {
        get => _primary.Foreground;
        set
        {
            _primary.Foreground = value;
            _copy.Foreground = value;
        }
    }

    /// <summary>Where the text sits when it fits (default: centered).</summary>
    public HorizontalAlignment FitAlignment
    {
        get => _fitAlignment;
        set
        {
            if (_fitAlignment != value)
            {
                _fitAlignment = value;
                Update();
            }
        }
    }

    /// <summary>
    /// Center the letters instead of the line box. The box keeps room for accents and descenders (and grows with emoji),
    /// so the letters sit about a pixel low next to an icon, which shows in the small resting island.
    /// </summary>
    public bool CentersLetters { get; set; }

    /// <summary>How far to move a measured line so its capitals and digits are centered where its box was.</summary>
    internal static double LetterShift(TextBlock text) =>
        text.BaselineOffset > 0 ? (text.DesiredSize.Height / 2) - (text.BaselineOffset - (CapHeight * text.FontSize / 2)) : 0;

    /// <summary>Height of a capital, in ems (Segoe UI and most interface fonts).</summary>
    private const double CapHeight = 0.7;

    /// <summary>False keeps overflowing text static with an ellipsis.</summary>
    public bool IsAnimationEnabled
    {
        get => _animationEnabled;
        set
        {
            if (_animationEnabled != value)
            {
                _animationEnabled = value;
                _scrollDistance = -1;
                Update();
            }
        }
    }

    private void Update()
    {
        var available = ActualWidth;

        // Natural size of the text on one line.
        _primary.MaxWidth = double.PositiveInfinity;
        _primary.TextTrimming = TextTrimming.None;
        _primary.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var textWidth = _primary.DesiredSize.Width;
        var textHeight = _primary.DesiredSize.Height;
        // Height starts as NaN (auto), and NaN comparisons are always false: check it explicitly.
        if (textHeight > 0 && (double.IsNaN(Height) || Math.Abs(Height - textHeight) > 0.5))
        {
            Height = textHeight; // the Canvas has no desired size of its own
        }

        Canvas.SetTop(_strip, CentersLetters ? LetterShift(_primary) : 0);
        _clip.Rect = new Rect(0, 0, Math.Max(0, available), Math.Max(0, ActualHeight));
        if (available <= 0)
        {
            return;
        }

        var overflows = textWidth > available + 0.5;
        if (overflows && _animationEnabled)
        {
            Canvas.SetLeft(_strip, 0);
            _copy.Visibility = Visibility.Visible;
            StartScroll(textWidth + Gap);
            return;
        }

        StopScroll();
        _copy.Visibility = Visibility.Collapsed;
        if (overflows)
        {
            // Static fallback: trimmed, left aligned.
            _primary.MaxWidth = available;
            _primary.TextTrimming = TextTrimming.CharacterEllipsis;
            Canvas.SetLeft(_strip, 0);
        }
        else
        {
            Canvas.SetLeft(_strip, _fitAlignment switch
            {
                HorizontalAlignment.Center or HorizontalAlignment.Stretch => (available - textWidth) / 2,
                HorizontalAlignment.Right => available - textWidth,
                _ => 0,
            });
        }
    }

    private void StartScroll(double distance)
    {
        if (_isScrolling && Math.Abs(distance - _scrollDistance) < 0.5)
        {
            return; // already scrolling this text
        }

        _isScrolling = true;
        _scrollDistance = distance;
        var visual = ElementCompositionPreview.GetElementVisual(_strip);
        var compositor = visual.Compositor;
        var scroll = TimeSpan.FromSeconds(distance / Speed);
        var total = Pause + scroll;
        var pauseFraction = (float)(Pause.TotalMilliseconds / total.TotalMilliseconds);

        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0f, 0f);
        animation.InsertKeyFrame(pauseFraction, 0f);
        // Ends exactly where the copy started, so the loop restart is seamless.
        animation.InsertKeyFrame(1f, (float)-distance, compositor.CreateLinearEasingFunction());
        animation.Duration = total;
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        visual.StartAnimation("Translation.X", animation);
    }

    private void StopScroll()
    {
        if (!_isScrolling)
        {
            return;
        }

        _isScrolling = false;
        _scrollDistance = -1;
        var visual = ElementCompositionPreview.GetElementVisual(_strip);
        visual.StopAnimation("Translation.X");
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
    }
}
