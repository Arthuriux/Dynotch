using System.Globalization;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Media;
using Dynotch.Core.Recording;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dynotch.App.Island;

/// <summary>Text/content of the island states. Event driven: the clock ticks once a minute and the
/// per-second ticker only runs while a live countdown/stopwatch is on screen.</summary>
public sealed partial class IslandWindow
{
    private readonly TimeProvider _time;
    private DispatcherQueueTimer? _clockTimer;
    private DispatcherQueueTimer? _secondTimer;
    private EqualizerBars _equalizer = null!;

    private void InitializeContentTimers()
    {
        _equalizer = new EqualizerBars(CompactBars);
        // The clock and counters line up with the title (MarqueeText.CentersLetters).
        var trailingShift = new TranslateTransform();
        CompactTrailing.RenderTransform = trailingShift;
        CompactTrailing.SizeChanged += (_, _) => trailingShift.Y = MarqueeText.LetterShift(CompactTrailing);
        _clockTimer = CreateTimer(() =>
        {
            RefreshContent();
            ScheduleClock();
        });
        _secondTimer = _dispatcher.CreateTimer();
        _secondTimer.Interval = TimeSpan.FromSeconds(1);
        _secondTimer.IsRepeating = true;
        _secondTimer.Tick += (_, _) =>
        {
            RefreshActivity();
            RefreshMedia();
        };
        ScheduleClock();
    }

    private void StopContentTimers()
    {
        _clockTimer?.Stop();
        _secondTimer?.Stop();
        _micTimer?.Stop();
    }

    /// <summary>Wakes up exactly at the next minute boundary.</summary>
    private void ScheduleClock()
    {
        if (_clockTimer is null)
        {
            return;
        }

        var now = _time.GetLocalNow();
        var next = now.AddSeconds(60 - now.Second).AddMilliseconds(-now.Millisecond + 20);
        _clockTimer.Interval = next - now;
        _clockTimer.Start();
    }

    private void OnStateChanged(object? sender, IslandStateChangedEventArgs e)
    {
        // Controller is thread-safe; tell it right away so peeks are not delayed.
        _interaction.ActivityChanged(e.Current, ActivityPeek.ShouldPeek(e));
        _dispatcher.TryEnqueue(RefreshContent);
    }

    internal void RefreshContent()
    {
        var now = _time.GetLocalNow().DateTime;
        var time = now.ToString("t", CultureInfo.CurrentCulture);
        var date = $"{now.ToString("dddd", CultureInfo.CurrentCulture)}, {now.ToString(CultureInfo.CurrentCulture.DateTimeFormat.MonthDayPattern, CultureInfo.CurrentCulture)}";

        ExpandedTime.Text = time;
        PanelTime.Text = time;
        ExpandedDate.Text = date;
        PanelDate.Text = date;

        var paused = _interaction.IsPaused;
        // "Do not disturb": the island stops opening on hover and only shows urgent things. The moon is lit while it is on.
        PauseButton.Content = "\uE708";
        PauseButton.Opacity = paused ? 1 : 0.6;
        PauseButton.Foreground = paused ? (Microsoft.UI.Xaml.Media.Brush)Root.Resources["IslandAccentBrush"] : (Microsoft.UI.Xaml.Media.Brush)Root.Resources["IslandPrimaryText"];
        var pauseLabel = Loc.Get(paused ? "Tray_Resume" : "Tray_Pause");
        ToolTipService.SetToolTip(PauseButton, pauseLabel);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PauseButton, pauseLabel);

        RefreshActivity();
        RefreshActivityList();
        RefreshNotifications();
        RefreshMedia(); // also lays out the panel cards
    }

    private void RefreshActivity()
    {
        var now = _time.GetLocalNow();
        var time = now.DateTime.ToString("t", CultureInfo.CurrentCulture);
        var activity = _states.Current;
        RefreshRecording(now);
        RefreshDownload();
        RefreshDiscord();
        RefreshTimer(now);
        CompactGlyph.Opacity = 1;
        CompactSlash.Visibility = Visibility.Collapsed;
        CompactTitle.Foreground = (Brush)Root.Resources["IslandPrimaryText"];

        if (activity is null)
        {
            var paused = _interaction.IsPaused;
            CompactGlyph.Text = "";
            CompactGlyph.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
            CompactGlyph.Foreground = (Brush)Root.Resources["IslandPrimaryText"];
            CompactTitle.Text = time;
            CompactTitle.FitAlignment = HorizontalAlignment.Center;
            CompactTitle.IsAnimationEnabled = false;
            CompactTrailing.Text = string.Empty;
            CompactBars.Visibility = Visibility.Collapsed;
            _equalizer.Update(playing: false, reduceMotion: true);

            ExpandedGlyph.Text = paused ? "" : "";
            ExpandedGlyph.Foreground = (Brush)Root.Resources["IslandPrimaryText"];
            RefreshExpandedBadge(null);
            ExpandedClock.Visibility = Visibility.Visible;
            ExpandedGeneric.ColumnSpacing = 18;
            ExpandedTitle.Text = paused ? Loc.Get("Island_Paused") : Loc.Get("App_Name");
            ExpandedSubtitle.Text = Loc.Get("Island_ClickForPanel");
            ApplyNotificationLayout(null);
            UpdateTickTimer();
            return;
        }

        var glyph = activity.Glyph ?? DefaultGlyph(activity.Kind);
        // "Recording saved" is good news: green check instead of the red recording color.
        var brush = new SolidColorBrush(activity.Payload is RecordingSavedPayload ? KindColor(IslandActivityKind.Media) : KindColor(activity.Kind));
        var live = LiveText(activity, now);

        CompactGlyph.Text = glyph;
        CompactGlyph.Visibility = Visibility.Visible;
        CompactGlyph.Foreground = brush;
        CompactTitle.Text = activity.Title ?? KindName(activity.Kind);
        // Media titles: centered when short, scrolling when long. Other activities stay left-aligned.
        CompactTitle.FitAlignment = activity.Kind == IslandActivityKind.Media ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        CompactTitle.IsAnimationEnabled = activity.Kind == IslandActivityKind.Media && MarqueeAllowed(IslandPresentation.Compact);
        var media = activity.Payload as MediaSnapshot;
        // Media: animated bars while playing, the music note otherwise. No trailing text.
        var showBars = media is { IsPlaying: true } && _shown != IslandPresentation.Hidden;
        CompactBars.Visibility = showBars ? Visibility.Visible : Visibility.Collapsed;
        CompactGlyph.Visibility = showBars ? Visibility.Collapsed : Visibility.Visible;
        _equalizer.SetColor(KindColor(activity.Kind));
        _equalizer.Update(showBars, ReduceMotion);
        CompactTrailing.Text = media is not null ? string.Empty : live ?? time;
        if (activity.Payload is RecordingPayload recording)
        {
            ApplyRecordingCompact(recording, now);
        }
        else if (activity.Payload is Dynotch.Core.Discord.DiscordVoicePayload call)
        {
            ApplyDiscordCompact(call.Voice);
        }
        else if (activity.Payload is Dynotch.Core.Timers.TimerPayload timer)
        {
            ApplyTimerCompact(timer.Timer, now);
        }
        else if (activity.Payload is Dynotch.Core.ControlCenter.VolumePayload volume)
        {
            glyph = VolumeGlyph(volume.Level);
            CompactGlyph.Text = glyph;
        }
        else if (media is not null && RunningTimer() is { } background)
        {
            // Spec §27: an active timer stays visible in the compact capsule even while music has the island.
            CompactTrailing.Text = Dynotch.Core.Timers.TimerFormat.Clock(background, now);
        }

        ExpandedGlyph.Text = glyph;
        ExpandedGlyph.Foreground = brush;
        RefreshExpandedBadge(activity);
        // Messages (notifications, copied, saved to tray) need the full width; other activities keep the clock.
        var isMessage = activity.Kind is IslandActivityKind.Notification or IslandActivityKind.FileDrop or IslandActivityKind.Clipboard
                        || (activity.Kind == IslandActivityKind.Recording && activity.Payload is not RecordingPayload);
        ExpandedClock.Visibility = isMessage
            ? Visibility.Collapsed
            : Visibility.Visible;
        // The grid keeps its column gap even with the clock hidden: without this the icon sits 18 px off the edge.
        ExpandedGeneric.ColumnSpacing = isMessage ? 0 : 18;
        ExpandedTitle.Text = activity.Title ?? KindName(activity.Kind);
        ExpandedSubtitle.Text = (live, activity.Subtitle) switch
        {
            ({ } l, { } s) => $"{l} · {s}",
            ({ } l, null) => l,
            (null, { } s) => s,
            _ => KindName(activity.Kind),
        };
        ApplyNotificationLayout(activity);
        UpdateTickTimer();
    }

    private void RefreshActivityList()
    {
        ActivityList.Children.Clear();
        var active = _states.Active;
        if (active.Count == 0)
        {
            ActivityList.Children.Add(new TextBlock
            {
                Text = Loc.Get("Panel_NoActivity"),
                FontSize = 12,
                Foreground = (Brush)Root.Resources["IslandSecondaryText"],
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var a in active.Take(5))
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = a.Glyph ?? DefaultGlyph(a.Kind),
                FontFamily = (FontFamily)Root.Resources["IconFont"],
                FontSize = 13,
                Foreground = new SolidColorBrush(KindColor(a.Kind)),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var title = new TextBlock
            {
                Text = a.Title ?? KindName(a.Kind),
                FontSize = 12.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)Root.Resources["IslandPrimaryText"],
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(title, 1);
            row.Children.Add(title);

            var priority = new TextBlock
            {
                Text = Loc.Get($"Priority_{a.Priority}"),
                FontSize = 11,
                Foreground = (Brush)Root.Resources["IslandSecondaryText"],
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(priority, 2);
            row.Children.Add(priority);

            ActivityList.Children.Add(row);
        }
    }

    /// <summary>Runs the 1 s ticker only while something on screen actually changes every second.</summary>
    private void UpdateTickTimer()
    {
        if (_secondTimer is null)
        {
            return;
        }

        var needsTick = (_shown != IslandPresentation.Hidden && _states.Current?.Payload is CountdownPayload or StopwatchPayload)
                        || MediaNeedsTick()
                        || RecordingNeedsTick()
                        || TimerNeedsTick();
        if (needsTick && !_secondTimer.IsRunning)
        {
            _secondTimer.Start();
        }
        else if (!needsTick && _secondTimer.IsRunning)
        {
            _secondTimer.Stop();
        }
    }

    private static string? LiveText(IslandActivity activity, DateTimeOffset now) => activity.Payload switch
    {
        CountdownPayload c => DurationFormatter.Format(c.Remaining(now)),
        StopwatchPayload s => DurationFormatter.Format(s.Elapsed(now)),
        RecordingPayload r => DurationFormatter.Format(r.Elapsed(now)),
        Dynotch.Core.Timers.TimerPayload t => Dynotch.Core.Timers.TimerFormat.Clock(t.Timer, now),
        Dynotch.Core.ControlCenter.VolumePayload v => v.Level.Muted ? Loc.Get("Control_Muted") : $"{Math.Round(v.Level.Volume * 100):0}%",
        Dynotch.Core.Browser.DownloadPayload { Download: { TotalBytes: > 0, State: Dynotch.Core.Browser.DownloadState.InProgress } d } =>
            $"{Math.Floor(d.Progress * 100):0}%",
        _ => null,
    };

    internal static string KindName(IslandActivityKind kind) => Loc.Get($"Kind_{kind}");

    internal static string DefaultGlyph(IslandActivityKind kind) => kind switch
    {
        IslandActivityKind.Media => "",
        IslandActivityKind.Notification => "",
        IslandActivityKind.Clipboard => "",
        IslandActivityKind.FileDrop => "",
        IslandActivityKind.Timer => "",
        IslandActivityKind.Recording => "",
        _ => "",
    };

    private static Color KindColor(IslandActivityKind kind) => kind switch
    {
        IslandActivityKind.Recording => Color.FromArgb(255, 255, 90, 95),
        IslandActivityKind.Notification => Color.FromArgb(255, 155, 140, 255),
        IslandActivityKind.Timer => Color.FromArgb(255, 255, 179, 71),
        IslandActivityKind.Clipboard => Color.FromArgb(255, 79, 209, 197),
        IslandActivityKind.Media => Color.FromArgb(255, 120, 220, 140),
        IslandActivityKind.FileDrop => Color.FromArgb(255, 100, 181, 246),
        _ => Color.FromArgb(255, 235, 235, 240),
    };
}
