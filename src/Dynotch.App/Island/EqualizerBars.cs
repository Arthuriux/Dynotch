using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Dynotch.App.Island;

/// <summary>
/// "Now playing" equalizer: each bar's vertical scale loops on the compositor thread with its own rhythm,
/// so the animation costs no CPU per frame. Stopped (bars resting low) while paused, hidden or with reduced motion.
/// </summary>
internal sealed class EqualizerBars(Panel host)
{
    // Per-bar keyframes (scale 0..1) and periods; deliberately different so the motion never looks synchronized.
    private static readonly (float[] Frames, double Seconds)[] Rhythms =
    [
        ([0.35f, 0.95f, 0.5f, 0.8f, 0.35f], 0.9),
        ([0.8f, 0.4f, 1f, 0.55f, 0.8f], 1.1),
        ([0.5f, 1f, 0.3f, 0.85f, 0.5f], 0.8),
        ([0.9f, 0.45f, 0.75f, 0.35f, 0.9f], 1.25),
    ];

    private static readonly float[] Resting = [0.35f, 0.6f, 0.45f, 0.3f];

    private bool _running;

    public void SetColor(Windows.UI.Color color)
    {
        var brush = new SolidColorBrush(color);
        foreach (var bar in host.Children.OfType<Rectangle>())
        {
            bar.Fill = brush;
        }
    }

    public void Update(bool playing, bool reduceMotion)
    {
        var animate = playing && !reduceMotion;
        if (animate == _running)
        {
            return;
        }

        _running = animate;
        var i = 0;
        foreach (var bar in host.Children.OfType<Rectangle>())
        {
            var visual = ElementCompositionPreview.GetElementVisual(bar);
            visual.CenterPoint = new Vector3((float)(bar.Width / 2), (float)bar.Height, 0); // grow from the bottom
            visual.StopAnimation("Scale.Y");

            if (animate)
            {
                var (frames, seconds) = Rhythms[i % Rhythms.Length];
                var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
                for (var k = 0; k < frames.Length; k++)
                {
                    animation.InsertKeyFrame(k / (float)(frames.Length - 1), frames[k]);
                }

                animation.Duration = TimeSpan.FromSeconds(seconds);
                animation.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Scale.Y", animation);
            }
            else
            {
                visual.Scale = new Vector3(1, Resting[i % Resting.Length], 1);
            }

            i++;
        }
    }
}
