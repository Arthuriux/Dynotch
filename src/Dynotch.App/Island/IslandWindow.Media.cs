using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Media;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Dynotch.App.Island;

/// <summary>Media player views of the island (expanded strip and panel card).</summary>
public sealed partial class IslandWindow
{
    private MediaModule? _media;
    private byte[]? _artBytes;
    private bool _seeking;
    private bool _updatingSeek;

    private void InitializeMedia(MediaModule media)
    {
        _media = media;

        // Track the user dragging the seek bar (the Slider marks pointer events handled, so listen with handledEventsToo).
        PanelSeek.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _seeking = true), true);
        PanelSeek.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => CommitSeek()), true);
        PanelSeek.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => CommitSeek()), true);
        PanelSeek.ValueChanged += (_, e) =>
        {
            if (!_updatingSeek && _seeking && CurrentMedia() is { HasTimeline: true } m)
            {
                PanelElapsed.Text = DurationFormatter.Format(m.Duration * e.NewValue);
            }
        };

        AutomationProperties.SetName(PanelSeek, Loc.Get("Media_Seek"));
        SetButton(PanelPrevious, "Media_Previous");
        SetButton(ExpandedPrevious, "Media_Previous");
        SetButton(PanelNext, "Media_Next");
        SetButton(ExpandedNext, "Media_Next");
        SetButton(PanelBack, "Media_Back");
        SetButton(PanelForward, "Media_Forward");
        SetButton(PanelShuffle, "Media_Shuffle");
    }

    private static void SetButton(Button button, string key)
    {
        var text = Loc.Get(key);
        AutomationProperties.SetName(button, text);
        ToolTipService.SetToolTip(button, text);
    }

    /// <summary>The media snapshot the island should show (from the active Media activity, if any).</summary>
    private MediaSnapshot? CurrentMedia() =>
        _states.Active.Select(a => a.Payload).OfType<MediaSnapshot>().FirstOrDefault(); // other Media-kind activities (song identified) carry other payloads

    /// <summary>Updates every media element; cheap enough to run once per second while visible.</summary>
    private void RefreshMedia()
    {
        var media = CurrentMedia();
        var now = _time.GetUtcNow();
        var isCurrent = _states.Current?.Payload is MediaSnapshot;

        ExpandedMedia.Visibility = isCurrent && media is not null ? Visibility.Visible : Visibility.Collapsed;
        ExpandedGeneric.Visibility = ExpandedMedia.Visibility == Visibility.Visible || ExpandedRecording.Visibility == Visibility.Visible
                                     || ExpandedDownload.Visibility == Visibility.Visible
                                     || ExpandedDiscord.Visibility == Visibility.Visible
                                     || ExpandedTimer.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;

        _panelHasMedia = media is not null;
        LayoutPanelCards();

        if (media is null)
        {
            SetArt(null);
            return;
        }

        var title = string.IsNullOrWhiteSpace(media.Title) ? Loc.Get("Media_UnknownTitle") : media.Title;
        var artist = media.Artist ?? string.Empty;
        ExpandedMediaTitle.Text = title;
        ExpandedMediaArtist.Text = artist;
        PanelMediaTitle.Text = title;
        PanelMediaArtist.Text = artist;
        PanelMediaSource.Text = string.IsNullOrWhiteSpace(media.Album) ? media.AppDisplayName : $"{media.Album} · {media.AppDisplayName}";
        UpdateMarquees();

        var progress = media.Progress(now);
        ExpandedMediaProgress.Value = progress;
        _expandedHasTimeline = media.HasTimeline;
        ExpandedMediaProgress.Visibility = media.HasTimeline && _expandedProgressFits ? Visibility.Visible : Visibility.Collapsed;

        var canSeek = media.HasTimeline && media.Can(MediaCapabilities.Seek);
        PanelSeek.IsEnabled = canSeek;
        PanelSeek.Visibility = media.HasTimeline ? Visibility.Visible : Visibility.Collapsed;
        if (!_seeking)
        {
            _updatingSeek = true;
            PanelSeek.Value = progress;
            _updatingSeek = false;
            PanelElapsed.Text = media.HasTimeline ? DurationFormatter.Format(media.EstimatePosition(now)) : string.Empty;
        }

        PanelRemaining.Text = media.HasTimeline ? "-" + DurationFormatter.Format(media.Duration - media.EstimatePosition(now)) : string.Empty;

        var playGlyph = media.IsPlaying ? "" : "";
        var playLabel = Loc.Get(media.IsPlaying ? "Media_Pause" : "Media_Play");
        foreach (var b in new[] { ExpandedPlayPause, PanelPlayPause })
        {
            b.Content = playGlyph;
            b.IsEnabled = media.Can(MediaCapabilities.PlayPause);
            AutomationProperties.SetName(b, playLabel);
            ToolTipService.SetToolTip(b, playLabel);
        }

        ExpandedPrevious.IsEnabled = PanelPrevious.IsEnabled = media.Can(MediaCapabilities.Previous);
        ExpandedNext.IsEnabled = PanelNext.IsEnabled = media.Can(MediaCapabilities.Next);
        PanelBack.IsEnabled = PanelForward.IsEnabled = canSeek;

        PanelShuffle.IsEnabled = media.Can(MediaCapabilities.Shuffle);
        PanelShuffle.Opacity = media.Shuffle == true ? 1 : 0.55;

        var repeat = media.Repeat ?? MediaRepeatMode.None;
        PanelRepeat.IsEnabled = media.Can(MediaCapabilities.Repeat);
        PanelRepeat.Content = repeat == MediaRepeatMode.Track ? "" : "";
        PanelRepeat.Opacity = repeat == MediaRepeatMode.None ? 0.55 : 1;
        SetButton(PanelRepeat, repeat switch
        {
            MediaRepeatMode.Track => "Media_RepeatTrack",
            MediaRepeatMode.List => "Media_RepeatList",
            _ => "Media_RepeatNone",
        });

        SetArt(media.Thumbnail);
    }

    /// <summary>Shows cover art; decoding happens once per image.</summary>
    private async void SetArt(byte[]? bytes)
    {
        if (ReferenceEquals(bytes, _artBytes))
        {
            return;
        }

        _artBytes = bytes;
        var image = await ImageDecoder.DecodeAsync(bytes, 320);
        if (ReferenceEquals(bytes, _artBytes))
        {
            ExpandedArt.Source = image;
            PanelArt.Source = image;
            // Video thumbnails are wide: the expanded cover takes their shape instead of cropping them to a square.
            _artAspect = image is { PixelWidth: > 0, PixelHeight: > 0 }
                ? Math.Clamp((double)image.PixelWidth / image.PixelHeight, 1, 16.0 / 9)
                : 1;
            ApplyExpandedMediaLayout(ExpandedMedia.ActualWidth, ExpandedMedia.ActualHeight);
            if (_mediaLayout is { } layout)
            {
                SizeMediaArt(layout, PanelMediaCard.ActualHeight);
            }
        }
    }

    /// <summary>Text only scrolls in the view that is on screen, and never with reduced motion.</summary>
    private bool MarqueeAllowed(IslandPresentation view) =>
        _shown == view && !ReduceMotion;

    /// <summary>Titles scroll when long; artist/source lines stay static (centered or trimmed).</summary>
    private void UpdateMarquees()
    {
        ExpandedMediaTitle.IsAnimationEnabled = MarqueeAllowed(IslandPresentation.Expanded);
        PanelMediaTitle.IsAnimationEnabled = MarqueeAllowed(IslandPresentation.Panel);
        ExpandedMediaArtist.IsAnimationEnabled = false;
        PanelMediaArtist.IsAnimationEnabled = false;
        PanelMediaSource.IsAnimationEnabled = false;
    }

    private bool MediaNeedsTick()
    {
        if (_shown is IslandPresentation.Hidden or IslandPresentation.Compact)
        {
            return false; // the compact capsule shows no progress
        }

        return CurrentMedia() is { IsPlaying: true, HasTimeline: true }
               && (_shown == IslandPresentation.Panel || _states.Current?.Payload is MediaSnapshot);
    }

    private void CommitSeek()
    {
        if (!_seeking)
        {
            return;
        }

        _seeking = false;
        if (CurrentMedia() is { HasTimeline: true } media && _media is not null)
        {
            _ = _media.SeekAsync(media.Duration * PanelSeek.Value);
        }
    }

    private void OnMediaPlayPause(object sender, RoutedEventArgs e) => _ = _media?.PlayPauseAsync();

    private void OnMediaNext(object sender, RoutedEventArgs e) => _ = _media?.NextAsync();

    private void OnMediaPrevious(object sender, RoutedEventArgs e) => _ = _media?.PreviousAsync();

    private void OnMediaForward(object sender, RoutedEventArgs e) => _ = _media?.SkipAsync(MediaModule.SkipInterval);

    private void OnMediaBack(object sender, RoutedEventArgs e) => _ = _media?.SkipAsync(-MediaModule.SkipInterval);

    private void OnMediaShuffle(object sender, RoutedEventArgs e) => _ = _media?.ToggleShuffleAsync();

    private void OnMediaRepeat(object sender, RoutedEventArgs e) => _ = _media?.CycleRepeatAsync();
}
