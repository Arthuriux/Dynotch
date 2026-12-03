using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Dynotch.App.Widgets;

/// <summary>Tiny line graph with a soft fill. Redrawn only when the data changes (at most once per sample).</summary>
internal sealed class Sparkline : Grid
{
    private readonly Polyline _line = new() { StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
    private readonly Polygon _fill = new() { Opacity = 0.18 };

    public Sparkline(Brush stroke, double width, double height)
    {
        Width = width;
        Height = height;
        _line.Stroke = stroke;
        _fill.Fill = stroke;
        Children.Add(_fill);
        Children.Add(_line);
    }

    /// <summary>Draws the values (oldest first). <paramref name="max"/> fixes the scale (e.g. 100 for percentages).</summary>
    public void Draw(IReadOnlyList<double> values, double? max = null, int capacity = 60)
    {
        var line = new PointCollection();
        var fill = new PointCollection();
        if (values.Count >= 2)
        {
            var top = max ?? Math.Max(1, values.Max() * 1.2);
            var step = Width / (capacity - 1);
            var x0 = Width - ((values.Count - 1) * step); // newest sample on the right edge
            fill.Add(new Point(x0, Height));
            for (var i = 0; i < values.Count; i++)
            {
                var p = new Point(x0 + (i * step), Height - (Math.Clamp(values[i] / top, 0, 1) * (Height - 2)) - 1);
                line.Add(p);
                fill.Add(p);
            }

            fill.Add(new Point(Width, Height));
        }

        _line.Points = line;
        _fill.Points = fill;
    }
}
