using System.Numerics;
using Dynotch.Core.Layout;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI;

namespace Dynotch.App.Island;

/// <summary>
/// GPU-rendered island background built with Windows App SDK Composition: a rounded-rectangle shape whose size and radius are driven by spring animations that run on the compositor thread
/// (no per-frame CPU work, no window resizing). The same animated geometry clips the XAML content, which
/// produces the "morph" effect when the island grows or shrinks.
/// </summary>
internal sealed class IslandSurface
{
    // Expression language: all positions derive from a single property set so shape and clip always agree.
    private const string OffsetInContent =
        "Vector2((p.Area.X - p.Size.X) * p.Align.X + p.Shift.X * p.Radius, (p.Area.Y - p.Size.Y) * p.Align.Y + p.Shift.Y * p.Radius)";
    private const string Size =
        "Vector2(p.Size.X + p.Grow.X * p.Radius, p.Size.Y + p.Grow.Y * p.Radius)";
    private const string Corner = "Vector2(p.Radius, p.Radius)";

    private readonly Compositor _compositor;
    private readonly CompositionPropertySet _props;
    private readonly ContainerVisual _root;
    private readonly ShapeVisual _shapeVisual;
    private readonly CompositionColorBrush _fill;
    private readonly CompositionSpriteShape _strokeShape;
    private readonly List<CompositionSpriteShape> _rings = [];
    private float _bounce = 0.74f;
    private Color _themeFill = Color.FromArgb(245, 14, 14, 18);
    private Color? _line;
    private static readonly TimeSpan SnapTime = TimeSpan.FromMilliseconds(1);
    private readonly CompositionColorBrush _stroke;

    public IslandSurface(UIElement surfaceHost, UIElement contentHost)
    {
        _compositor = ElementCompositionPreview.GetElementVisual(surfaceHost).Compositor;

        _props = _compositor.CreatePropertySet();
        _props.InsertVector2("Size", new Vector2(100, 32));
        _props.InsertScalar("Radius", 16);
        _props.InsertVector2("Area", new Vector2(100, 32)); // island area (canvas minus padding)
        _props.InsertVector2("Pad", Vector2.Zero);          // left/top padding of the area inside the canvas
        _props.InsertVector2("Align", new Vector2(0.5f, 0));
        _props.InsertVector2("Grow", Vector2.Zero);         // notch: extend past the fused edge by the radius
        _props.InsertVector2("Shift", Vector2.Zero);

        var geometry = _compositor.CreateRoundedRectangleGeometry();
        Bind(geometry, "Vector2(p.Pad.X, p.Pad.Y) + " + OffsetInContent);

        _fill = _compositor.CreateColorBrush(Color.FromArgb(245, 14, 14, 18));
        _stroke = _compositor.CreateColorBrush(Color.FromArgb(34, 255, 255, 255));
        var shape = _compositor.CreateSpriteShape(geometry);
        shape.FillBrush = _fill;
        shape.StrokeBrush = _stroke;
        shape.StrokeThickness = 1;
        _strokeShape = shape;

        _shapeVisual = _compositor.CreateShapeVisual();
        _shapeVisual.Shapes.Add(shape);

        // Note: a LayerVisual + DropShadow renders as an opaque block inside a per-pixel-transparent window
        // (verified on Windows 11 / WinAppSDK 1.8), so the island currently relies on its hairline border.
        // A soft shadow is tracked as a polish item (see CHANGELOG "Known limitations").
        _root = _compositor.CreateContainerVisual();
        _root.Children.InsertAtTop(_shapeVisual);
        ElementCompositionPreview.SetElementChildVisual(surfaceHost, _root);

        // The content host is laid out at the island area (offset by Pad), so its clip excludes Pad.
        var clipGeometry = _compositor.CreateRoundedRectangleGeometry();
        Bind(clipGeometry, OffsetInContent);
        ElementCompositionPreview.GetElementVisual(contentHost).Clip = _compositor.CreateGeometricClip(clipGeometry);
    }

    /// <summary>Applies a new placement (canvas size, padding, alignment, notch edge).</summary>
    public void SetLayout(PlacementResult placement)
    {
        var canvas = new Vector2((float)placement.CanvasSize.Width, (float)placement.CanvasSize.Height);
        _root.Size = canvas;
        _shapeVisual.Size = canvas;

        var p = placement.Padding;
        _props.InsertVector2("Pad", new Vector2((float)p.Left, (float)p.Top));
        _props.InsertVector2("Area", new Vector2((float)(placement.CanvasSize.Width - p.Left - p.Right), (float)(placement.CanvasSize.Height - p.Top - p.Bottom)));
        _props.InsertVector2("Align", new Vector2((float)placement.Alignment.X, (float)placement.Alignment.Y));

        var e = placement.Edge;
        _props.InsertVector2("Grow", new Vector2(Math.Abs(e.X), Math.Abs(e.Y)));
        _props.InsertVector2("Shift", new Vector2(Math.Min(e.X, 0), Math.Min(e.Y, 0)));
    }

    /// <summary>Applies an island theme: fill (with transparency), border and the glow/shadow rings.</summary>
    /// <param name="opacity">Extra opacity from the island settings, multiplied with the theme's.</param>
    public void SetTheme(Dynotch.Core.Themes.IslandTheme theme, double opacity)
    {
        var bg = theme.BackgroundColor.WithOpacity(theme.BackgroundOpacity * opacity);
        _themeFill = Color.FromArgb(bg.A, bg.R, bg.G, bg.B);
        _fill.Color = _line is { } line ? line : _themeFill;
        var border = theme.BorderColor;
        _stroke.Color = Color.FromArgb(border.A, border.R, border.G, border.B);
        _strokeShape.StrokeThickness = (float)theme.BorderThickness;
        _bounce = (float)theme.Bounce;
        RebuildRings(theme.ShadowTint, theme.ShadowIntensity, theme.ShadowSize);
    }

    /// <summary>Fills the island with <paramref name="accent"/> while it is a thin line (null: the theme's background again).</summary>
    public void SetLine(Dynotch.Core.Themes.ThemeColor? accent)
    {
        _line = accent is { } a ? Color.FromArgb(220, a.R, a.G, a.B) : null;
        _fill.Color = _line ?? _themeFill;
    }

    /// <summary>
    /// Soft shadow / glow drawn as concentric stroked rings around the shape, fading outwards. Unlike a DropShadow on a
    /// LayerVisual, this renders correctly in a per-pixel-transparent window, stays on the GPU and follows every animation
    /// because the rings share the island's expressions.
    /// </summary>
    private void RebuildRings(Dynotch.Core.Themes.ThemeColor color, double intensity, double size)
    {
        foreach (var ring in _rings)
        {
            _shapeVisual.Shapes.Remove(ring);
        }

        _rings.Clear();
        if (intensity <= 0.001 || size < 1)
        {
            return;
        }

        var count = Math.Clamp((int)Math.Round(size * 1.5), 3, 16);
        var step = size / count;
        for (var i = 1; i <= count; i++)
        {
            var falloff = 1 - ((i - 1) / (double)count);
            var alpha = (byte)Math.Clamp(Math.Round(255 * intensity * 0.42 * falloff * falloff), 0, 255);
            var geometry = _compositor.CreateRoundedRectangleGeometry();
            Bind(geometry, "Vector2(p.Pad.X, p.Pad.Y) + " + OffsetInContent, (i - 0.5) * step);
            var ring = _compositor.CreateSpriteShape(geometry);
            ring.StrokeBrush = _compositor.CreateColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
            ring.StrokeThickness = (float)(step + 0.6);
            _shapeVisual.Shapes.Insert(0, ring); // behind the island body
            _rings.Add(ring);
        }
    }

    /// <summary>Moves the island to a new size/radius/visibility.</summary>
    /// <param name="animate">False snaps immediately (reduce motion, first layout).</param>
    /// <param name="speed">1 = default; larger is faster.</param>
    public void TransitionTo(DipSize size, double radius, bool visible, bool animate, double speed)
    {
        var targetSize = new Vector2((float)size.Width, (float)size.Height);
        var targetRadius = (float)radius;
        var targetOpacity = visible ? 1f : 0f;

        if (!animate)
        {
            // A 1 ms animation instead of StopAnimation + Insert: stopping a spring that had just started and writing the
            // value in the same frame could leave the stopped animation's value (seen as a square island after a
            // settings slider moved right as the island morphed from the panel).
            var snapSize = _compositor.CreateVector2KeyFrameAnimation();
            snapSize.InsertKeyFrame(1f, targetSize);
            snapSize.Duration = SnapTime;
            _props.StartAnimation("Size", snapSize);
            var snapRadius = _compositor.CreateScalarKeyFrameAnimation();
            snapRadius.InsertKeyFrame(1f, targetRadius);
            snapRadius.Duration = SnapTime;
            _props.StartAnimation("Radius", snapRadius);
            var snapOpacity = _compositor.CreateScalarKeyFrameAnimation();
            snapOpacity.InsertKeyFrame(1f, targetOpacity);
            snapOpacity.Duration = SnapTime;
            _root.StartAnimation("Opacity", snapOpacity);
            return;
        }

        // Slightly under-damped spring: a subtle bounce, settles in ~350 ms at speed 1.
        var period = TimeSpan.FromMilliseconds(Math.Clamp(52 / speed, 8, 250));
        var sizeSpring = _compositor.CreateSpringVector2Animation();
        sizeSpring.FinalValue = targetSize;
        sizeSpring.DampingRatio = _bounce; // theme "animation": lower = bouncier
        sizeSpring.Period = period;
        _props.StartAnimation("Size", sizeSpring);

        var radiusSpring = _compositor.CreateSpringScalarAnimation();
        radiusSpring.FinalValue = targetRadius;
        radiusSpring.DampingRatio = 0.9f;
        radiusSpring.Period = period;
        _props.StartAnimation("Radius", radiusSpring);

        var fade = _compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, targetOpacity);
        fade.Duration = TimeSpan.FromMilliseconds(Math.Clamp(180 / speed, 16, 800));
        _root.StartAnimation("Opacity", fade);
    }

    /// <summary>Fades/scales a content panel in or out (composition-only, no layout).</summary>
    public void AnimateContent(FrameworkElement element, bool show, bool animate, double speed, bool delayed)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3((float)(element.Width / 2), (float)(element.Height / 2), 0);
        var opacity = show ? 1f : 0f;
        var scale = show ? Vector3.One : new Vector3(0.94f, 0.94f, 1f);

        if (!animate)
        {
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Scale");
            visual.Opacity = opacity;
            visual.Scale = scale;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(Math.Clamp((show ? 220 : 110) / speed, 16, 900));
        var ease = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0f), new Vector2(0f, 1f));

        var fade = _compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, opacity, ease);
        fade.Duration = duration;
        if (show && delayed)
        {
            fade.DelayTime = TimeSpan.FromMilliseconds(70 / speed);
            fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }

        var grow = _compositor.CreateVector3KeyFrameAnimation();
        grow.InsertKeyFrame(1f, scale, ease);
        grow.Duration = duration;

        visual.StartAnimation("Opacity", fade);
        visual.StartAnimation("Scale", grow);
    }

    private void Bind(CompositionRoundedRectangleGeometry geometry, string offsetExpression, double inflate = 0)
    {
        if (inflate == 0)
        {
            Start(geometry, "Offset", offsetExpression);
            Start(geometry, "Size", Size);
            Start(geometry, "CornerRadius", Corner);
            return;
        }

        // Same shape grown by "inflate" on every side (used by the glow rings).
        var d = inflate.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        Start(geometry, "Offset", $"({offsetExpression}) - Vector2({d}, {d})");
        Start(geometry, "Size", $"({Size}) + Vector2(2 * {d}, 2 * {d})");
        Start(geometry, "CornerRadius", $"Vector2(p.Radius + {d}, p.Radius + {d})");
    }

    private void Start(CompositionObject target, string property, string expression)
    {
        var animation = _compositor.CreateExpressionAnimation(expression);
        animation.SetReferenceParameter("p", _props);
        target.StartAnimation(property, animation);
    }
}

