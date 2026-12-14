using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Island;

/// <summary>
/// The panel's media card rearranges itself for low panel heights instead of cutting off the controls:
/// full (cover, times, all buttons) → medium (smaller cover, no times or source line) → compact (a tall cover on the
/// left; title, seek bar and shuffle / previous / play / next / repeat on its right).
/// </summary>
public sealed partial class IslandWindow
{
    private enum MediaCardLayout { Full, Medium, Compact }

    // Card heights (DIPs, padding included) below which the next, smaller layout is used.
    private const double MediaFullMinHeight = 172;
    private const double MediaMediumMinHeight = 138;

    private MediaCardLayout? _mediaLayout;

    private void OnPanelMediaCardSizeChanged(object sender, SizeChangedEventArgs e) => ApplyMediaCardLayout(e.NewSize.Height);

    private void ApplyMediaCardLayout(double height)
    {
        var layout = height >= MediaFullMinHeight ? MediaCardLayout.Full
            : height >= MediaMediumMinHeight ? MediaCardLayout.Medium
            : MediaCardLayout.Compact;
        if (layout == _mediaLayout)
        {
            if (layout == MediaCardLayout.Compact)
            {
                SizeMediaArt(layout, height); // the cover follows the card's height
            }

            return;
        }

        _mediaLayout = layout;
        _log.LogDebug("Panel media card {Height:0} DIP tall: {Layout} layout.", height, layout);
        var compact = layout == MediaCardLayout.Compact;
        PanelMediaSource.Visibility = layout == MediaCardLayout.Full ? Visibility.Visible : Visibility.Collapsed;
        PanelTimes.Visibility = layout == MediaCardLayout.Full ? Visibility.Visible : Visibility.Collapsed;
        PanelSideButtons.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        PanelBack.Visibility = PanelForward.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;

        // Compact: the cover takes the card's whole height on the left; title, seek bar and controls stack on its right.
        Move(PanelArtBox, compact ? PanelMediaGrid : PanelMediaHeader);
        PanelMediaGrid.ColumnDefinitions.Clear();
        PanelMediaGrid.ColumnSpacing = 0;
        if (compact)
        {
            PanelMediaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            PanelMediaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            PanelMediaGrid.ColumnSpacing = 12;
            Grid.SetRowSpan(PanelArtBox, 5);
        }
        else
        {
            Grid.SetRowSpan(PanelArtBox, 1);
        }

        var column = compact ? 1 : 0;
        Grid.SetColumn(PanelArtBox, 0);
        Grid.SetColumn(PanelMediaHeader, column);
        Grid.SetColumn(PanelSeek, column);
        Grid.SetColumn(PanelTimes, column);
        Grid.SetColumn(PanelControls, column);
        PanelControls.Spacing = compact ? 0 : 2;
        FitCompactControls(compact);
        PanelMediaHeader.ColumnSpacing = compact ? 0 : 12; // its cover column is empty while the cover sits outside
        SizeMediaArt(layout, height);
    }

    /// <summary>Compact: the cover is as tall as the card's content; otherwise a fixed size per layout.</summary>
    private void SizeMediaArt(MediaCardLayout layout, double cardHeight)
    {
        var inner = cardHeight - PanelMediaCard.Padding.Top - PanelMediaCard.Padding.Bottom;
        PanelArtBox.Width = PanelArtBox.Height = layout switch
        {
            MediaCardLayout.Full => 60,
            MediaCardLayout.Medium => 48,
            _ => Math.Clamp(inner, 44, 110),
        };
        PanelArtBox.VerticalAlignment = layout == MediaCardLayout.Compact ? VerticalAlignment.Center : VerticalAlignment.Stretch;
    }

    /// <summary>
    /// Compact: the card has ~90 DIPs inside; title (~36) + seek bar + buttons only fit with smaller buttons, a tighter
    /// seek bar and no row spacing. Leaving compact gives the styles their sizes back.
    /// </summary>
    private void FitCompactControls(bool compact)
    {
        PanelMediaGrid.RowSpacing = compact ? 0 : 2;
        PanelSeek.Margin = compact ? new Thickness(0, -6, 0, -10) : new Thickness(0, 0, 0, -10);
        foreach (var button in new[] { PanelPrevious, PanelNext, PanelShuffle, PanelRepeat })
        {
            if (compact)
            {
                button.Width = button.Height = 28;
            }
            else
            {
                button.ClearValue(FrameworkElement.WidthProperty);
                button.ClearValue(FrameworkElement.HeightProperty);
            }
        }

        if (compact)
        {
            PanelPlayPause.Width = PanelPlayPause.Height = 32;
            PanelPlayPause.FontSize = 16;
        }
        else
        {
            PanelPlayPause.ClearValue(FrameworkElement.WidthProperty);
            PanelPlayPause.ClearValue(FrameworkElement.HeightProperty);
            PanelPlayPause.ClearValue(Control.FontSizeProperty);
        }
    }

    private static void Move(FrameworkElement element, Panel host)
    {
        if (element.Parent is Panel current && current != host)
        {
            current.Children.Remove(element);
            host.Children.Add(element);
        }
    }
}
