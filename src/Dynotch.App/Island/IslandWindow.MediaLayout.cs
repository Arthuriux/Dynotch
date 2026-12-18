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
        PlaceSideButtons(compact);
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
        var height = layout switch
        {
            MediaCardLayout.Full => 60,
            MediaCardLayout.Medium => 48,
            _ => Math.Clamp(inner, 44, 110),
        };
        // The cover takes the image's shape (a wide video thumbnail isn't cropped to a square); in compact it may not
        // take more than a third of the card's width, and then shrinks with its shape.
        var width = height * _artAspect;
        if (layout == MediaCardLayout.Compact && PanelMediaCard.ActualWidth > 0)
        {
            width = Math.Min(width, Math.Max(44, PanelMediaCard.ActualWidth * 0.33));
            height = width / _artAspect;
        }

        PanelArtBox.Width = width;
        PanelArtBox.Height = height;
        PanelArtBox.VerticalAlignment = layout == MediaCardLayout.Compact ? VerticalAlignment.Center : VerticalAlignment.Stretch;
    }

    // ------------------------------------------------------------ expanded island

    /// <summary>Width the title needs next to the cover and controls before the skip buttons give way (DIP).</summary>
    private const double ExpandedTitleMinWidth = 90;
    private bool _expandedMediaNarrow;
    private bool _expandedHasTimeline = true;
    private bool _expandedProgressFits = true;

    /// <summary>Width ÷ height of the current cover, from 1 (square) to 16:9 (video thumbnail).</summary>
    private double _artAspect = 1;

    /// <summary>Card height (DIP) from which a narrow card can stack its controls under the title.</summary>
    private const double ExpandedTwoRowsFrom = 72;
    private const double ExpandedControlsRow = 36;

    /// <summary>
    /// The expanded media card follows its size. Wide enough: one row, cover as tall as the card and shaped like the
    /// image (square cover, wide video thumbnail), never cropped. Narrow: cover and title on top, the three controls
    /// centred below. Narrow and too low for two rows: play/pause alone, and the mouse wheel skips tracks.
    /// </summary>
    private void OnExpandedMediaSizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyExpandedMediaLayout(e.NewSize.Width, e.NewSize.Height);

    private void ApplyExpandedMediaLayout(double width, double height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        const double skipButtons = 84; // previous + next with their spacing
        const double playButton = 48;
        var spacing = ExpandedMedia.ColumnSpacing;
        // One row: the cover first shrinks (keeping its shape) to leave the title its room; the layout only changes
        // when even a small cover doesn't fit.
        var roomForArt = width - spacing * 2 - ExpandedTitleMinWidth - playButton - skipButtons;
        var oneRowArtWidth = Math.Min(Math.Clamp(height, 28, 150) * _artAspect, roomForArt);
        var narrow = oneRowArtWidth < 40;
        var layout = !narrow ? ExpandedMediaLayout.OneRow
            : height >= ExpandedTwoRowsFrom ? ExpandedMediaLayout.TwoRows
            : ExpandedMediaLayout.PlayOnly;

        var twoRows = layout == ExpandedMediaLayout.TwoRows;
        double art, artWidth;
        if (layout == ExpandedMediaLayout.OneRow)
        {
            artWidth = oneRowArtWidth;
            art = artWidth / _artAspect;
        }
        else
        {
            art = twoRows ? Math.Clamp(height - ExpandedControlsRow - 4, 28, 64) : Math.Clamp(height, 28, 150);
            // A wide thumbnail may not take more than half the card's width; it shrinks with its shape.
            artWidth = Math.Min(art * _artAspect, width / 2);
            art = artWidth / _artAspect;
        }

        ExpandedArtBox.Width = artWidth;
        ExpandedArtBox.Height = art;
        ExpandedArtBox.CornerRadius = new CornerRadius(Math.Round(art * 0.19));

        ExpandedMedia.RowDefinitions.Clear();
        ExpandedMedia.RowSpacing = 0;
        if (twoRows)
        {
            ExpandedMedia.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            ExpandedMedia.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            ExpandedMedia.RowSpacing = 4;
        }

        Grid.SetRow(ExpandedMediaControls, twoRows ? 1 : 0);
        Grid.SetColumn(ExpandedMediaControls, twoRows ? 0 : 2);
        Grid.SetColumnSpan(ExpandedMediaControls, twoRows ? 3 : 1);
        ExpandedMediaControls.HorizontalAlignment = twoRows ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        Grid.SetColumnSpan(ExpandedMediaText, twoRows ? 2 : 1);

        // Low title area: the progress bar goes first, then the artist line.
        var textHeight = twoRows ? height - ExpandedControlsRow - 4 : height;
        _expandedProgressFits = textHeight >= 50;
        ExpandedMediaProgress.Visibility = _expandedHasTimeline && _expandedProgressFits ? Visibility.Visible : Visibility.Collapsed;
        ExpandedMediaArtist.Visibility = textHeight >= 34 ? Visibility.Visible : Visibility.Collapsed;

        var playOnly = layout == ExpandedMediaLayout.PlayOnly;
        ExpandedPrevious.Visibility = ExpandedNext.Visibility = playOnly ? Visibility.Collapsed : Visibility.Visible;
        _expandedMediaNarrow = playOnly;
        if (layout != _expandedMediaLayout)
        {
            _expandedMediaLayout = layout;
            _log.LogDebug("Expanded media card {Width:0}x{Height:0} DIP: {Layout} layout.", width, height, layout);
        }
    }

    private enum ExpandedMediaLayout { OneRow, TwoRows, PlayOnly }

    private ExpandedMediaLayout? _expandedMediaLayout;

    /// <summary>Play-only layout: wheel up = previous track, wheel down = next.</summary>
    private void OnExpandedMediaWheel(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_expandedMediaNarrow || _media is null)
        {
            return;
        }

        var delta = e.GetCurrentPoint(ExpandedMedia).Properties.MouseWheelDelta;
        if (delta == 0)
        {
            return;
        }

        e.Handled = true;
        _ = delta > 0 ? _media.PreviousAsync() : _media.NextAsync();
    }

    private bool _panelHeaderNarrow;

    /// <summary>
    /// A narrow panel cut the clock under the header buttons and trimmed the date to a letter or two: the clock gets
    /// a smaller font and the date steps aside there.
    /// </summary>
    private void OnPanelHeaderSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _panelHeaderNarrow = e.NewSize.Width < 480;
        PanelTime.FontSize = _panelHeaderNarrow ? 21 : 28;
        PanelDate.Visibility = _panelHeaderNarrow || PanelPrivacy.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Panel body width (DIP) below which the player takes the whole row when only the activity list is beside it.</summary>
    private const double PanelBodySoloMediaBelow = 560;
    private bool _panelBodyNarrow;

    private void OnPanelBodySizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < PanelBodySoloMediaBelow;
        if (narrow != _panelBodyNarrow)
        {
            _panelBodyNarrow = narrow;
            LayoutPanelCards();
        }
    }

    /// <summary>
    /// Compact: lyrics and identify-song join the controls row (lyrics beside shuffle, identify after repeat) instead of
    /// the column beside the title, which has no room. Otherwise they go back to that column, in their order.
    /// </summary>
    private void PlaceSideButtons(bool compact)
    {
        foreach (var button in new Button[] { PanelIdentifySong, PanelLyricsButton })
        {
            if (button.Parent is Panel parent)
            {
                parent.Children.Remove(button);
            }
        }

        if (compact)
        {
            PanelControls.Children.Insert(0, PanelLyricsButton);
            PanelControls.Children.Add(PanelIdentifySong);
            PanelLyricsButton.Width = PanelLyricsButton.Height = PanelIdentifySong.Width = PanelIdentifySong.Height = 28;
        }
        else
        {
            PanelSideButtons.Children.Add(PanelIdentifySong);
            PanelSideButtons.Children.Add(PanelLyricsButton);
            foreach (var button in new Button[] { PanelIdentifySong, PanelLyricsButton })
            {
                button.ClearValue(FrameworkElement.WidthProperty);
                button.ClearValue(FrameworkElement.HeightProperty);
            }
        }

        PanelSideButtons.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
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
