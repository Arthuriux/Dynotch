using Dynotch.App.Recording;
using Dynotch.Core.Displays;
using Dynotch.Core.Hotkeys;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Recording;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Island;

/// <summary>
/// Screen recording in the island (spec §14): while capturing, the compact state shrinks to a small capsule with a red
/// dot and the duration; hovering shows the duration, the microphone level and pause/continue/stop. The panel has a
/// page to choose what to record.
/// </summary>
public sealed partial class IslandWindow
{
    private const double RecordingCapsuleWidth = 112;

    private RecordingController? _recording;
    private DispatcherQueueTimer? _micTimer;
    private bool _capsule;
    private bool _pulse;

    // Panel page elements (built in code).
    private Grid? _recordChooser;
    private Grid? _recordLive;
    private TextBlock? _recordLiveTime;
    private TextBlock? _recordLiveStatus;
    private StackPanel? _recordLiveMic;
    private ProgressBar? _recordLiveMicLevel;
    private Button? _recordLivePause;
    private StackPanel? _recordAudio;
    private TextBlock? _recordHint;

    private void InitializeRecording(RecordingController recording)
    {
        _recording = recording;
        recording.OwnerWindow = Hwnd;
        recording.ExcludeFromCapture(Hwnd);
        recording.Module.StateChanged += (_, _) => _dispatcher.TryEnqueue(() =>
        {
            RefreshContent();
            if (_panelView == PanelPage.Record)
            {
                RefreshRecordPage();
            }
        });

        _micTimer = _dispatcher.CreateTimer();
        _micTimer.Interval = TimeSpan.FromMilliseconds(80);
        _micTimer.IsRepeating = true;
        _micTimer.Tick += (_, _) => RefreshMicLevel();

        SetButtonLabel(RecordButton, "Rec_PanelTitle");
        SetButtonLabel(SearchButton, "Tray_ScreenSearch");
        SetButton(PanelIdentifySong, "Music_Identify");
        SetButton(IdentifySongButton, "Music_Identify");
        if (!Dynotch.Core.Installation.ProductInfo.SongRecognition)
        {
            PanelIdentifySong.Visibility = Visibility.Collapsed;
            IdentifySongButton.Visibility = Visibility.Collapsed;
        }
        SetButton(PhoneButton, "Transfer_Title");
        SetButton(ExpandedRecStop, "Rec_Stop");
        BuildRecordPage();
    }

    private RecordingPayload? CurrentRecording() => _states.Current?.Payload as RecordingPayload;

    /// <summary>Compact width: a small capsule while recording.</summary>
    private double CompactWidthSetting()
    {
        var width = _settings.Current.Island.CompactWidth;
        return _capsule ? Math.Min(width, RecordingCapsuleWidth) : width;
    }

    /// <summary>Called from <see cref="RefreshActivity"/>: switches the capsule size and fills the recording views.</summary>
    private void RefreshRecording(DateTimeOffset now)
    {
        var recording = CurrentRecording();
        var capsule = recording is not null;
        if (capsule != _capsule)
        {
            _capsule = capsule;
            var s = _settings.Current.Island;
            CompactInner.Width = CompactWidthSetting();
            CompactView.Width = CompactWidthSetting() * s.Scale;
            ApplyPresentation(_shown, animate: true);
        }

        ExpandedRecording.Visibility = recording is null ? Visibility.Collapsed : Visibility.Visible;
        if (recording is null)
        {
            _micTimer?.Stop();
            return;
        }

        var elapsed = DurationFormatter.Format(recording.Elapsed(now));
        var paused = recording.State == RecordingState.Paused;
        var saving = recording.State == RecordingState.Stopping;
        ExpandedRecTime.Text = elapsed;
        ExpandedRecStatus.Text = string.IsNullOrEmpty(recording.SourceName)
            ? Loc.Get(paused ? "Rec_Paused" : saving ? "Rec_Saving" : "Rec_Recording")
            : $"{Loc.Get(paused ? "Rec_Paused" : saving ? "Rec_Saving" : "Rec_Recording")} · {recording.SourceName}";
        ExpandedRecPause.Content = paused ? "" : "";
        SetButton(ExpandedRecPause, paused ? "Rec_Resume" : "Rec_Pause");
        ExpandedRecPause.IsEnabled = !saving;
        ExpandedRecStop.IsEnabled = !saving;

        var hasMic = _recording?.Module.HasMicrophone == true;
        ExpandedRecMic.Visibility = hasMic ? Visibility.Visible : Visibility.Collapsed;

        // Blinking dot while recording (steady when paused or with reduced motion).
        var blink = recording.State == RecordingState.Recording && !ReduceMotion;
        _pulse = blink && !_pulse;
        var dotOpacity = blink && _pulse ? 0.35 : 1.0;
        ExpandedRecGlyph.Opacity = dotOpacity;
        ExpandedRecGlyph.Text = paused ? "" : "";

        var micVisible = hasMic && _shown is IslandPresentation.Expanded or IslandPresentation.Panel;
        if (micVisible && _micTimer is { IsRunning: false })
        {
            _micTimer.Start();
        }
        else if (!micVisible)
        {
            _micTimer?.Stop();
        }

        if (_panelView == PanelPage.Record)
        {
            RefreshRecordLive(recording, elapsed, hasMic);
        }
    }

    /// <summary>Compact capsule content for an active recording.</summary>
    private void ApplyRecordingCompact(RecordingPayload recording, DateTimeOffset now)
    {
        CompactTitle.Text = DurationFormatter.Format(recording.Elapsed(now));
        CompactTitle.FitAlignment = HorizontalAlignment.Left;
        CompactTitle.IsAnimationEnabled = false;
        CompactTrailing.Text = string.Empty;
        CompactGlyph.Text = recording.State == RecordingState.Paused ? "" : "";
        CompactGlyph.Opacity = ExpandedRecGlyph.Opacity;
    }

    private void RefreshMicLevel()
    {
        var level = _recording?.Module.MicrophoneLevel ?? 0;
        // Perceptual scale: quiet speech should still move the bar.
        var shown = Math.Clamp(Math.Sqrt(level), 0, 1);
        ExpandedRecMicLevel.Value = shown;
        if (_recordLiveMicLevel is not null)
        {
            _recordLiveMicLevel.Value = shown;
        }
    }

    private bool RecordingNeedsTick() =>
        _shown != IslandPresentation.Hidden && CurrentRecording() is { State: RecordingState.Recording };

    private void OnRecordingPause(object sender, RoutedEventArgs e) => _recording?.Module.TogglePause();

    private void OnRecordingStop(object sender, RoutedEventArgs e)
    {
        if (_recording is not null)
        {
            _ = _recording.Module.StopRecordingAsync();
        }
    }

    private void OnPhoneTransfer(object sender, RoutedEventArgs e)
    {
        _interaction.Collapse();
        App.Current.ShowTransfer();
    }

    private void OnIdentifySong(object sender, RoutedEventArgs e)
    {
        _interaction.Collapse();
        if (App.Services.GetService(typeof(Dynotch.Core.Music.SongRecognitionModule)) is Dynotch.Core.Music.SongRecognitionModule music)
        {
            _ = music.IdentifyAsync();
        }
    }

    /// <summary>A tap on the "recording saved" message opens the library; on an identified song, the songs window.</summary>
    private bool TryHandleRecordingTap()
    {
        if (_shown == IslandPresentation.Expanded && _states.Current?.Payload is Dynotch.Core.Music.SongPayload)
        {
            _interaction.Collapse();
            App.Current.ShowSongs();
            return true;
        }

        if (_shown == IslandPresentation.Expanded && _states.Current?.Payload is RecordingSavedPayload && _recording is not null)
        {
            _interaction.Collapse();
            _states.Dismiss(RecordingModule.MessageActivityId);
            _recording.ShowLibrary();
            return true;
        }

        return false;
    }

    // ---------------------------------------------------------------- panel page

    private void OnScreenSearchClick(object sender, RoutedEventArgs e)
    {
        _interaction.Collapse();
        _ = App.Services.GetService(typeof(Dynotch.App.ScreenSearch.ScreenSearchController)) is Dynotch.App.ScreenSearch.ScreenSearchController search
            ? search.StartAsync()
            : Task.CompletedTask;
    }

    private void OnRecordViewClick(object sender, RoutedEventArgs e) =>
        ShowPanelView(_panelView == PanelPage.Record ? PanelPage.Home : PanelPage.Record);

    private void BuildRecordPage()
    {
        PanelRecord.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PanelRecord.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PanelRecord.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _recordChooser = new Grid { ColumnSpacing = 8 };
        var targets = new (string Glyph, string Key, Action<Button> OnClick)[]
        {
            ("", "Rec_TargetCurrent", _ => StartFromPanel(CaptureTarget.CurrentScreen)),
            ("", "Rec_TargetMonitor", ShowMonitorMenu),
            ("", "Rec_TargetWindow", _ => StartFromPanel(CaptureTarget.Window)),
            ("", "Rec_TargetRegion", _ => StartFromPanel(CaptureTarget.Region)),
        };
        for (var i = 0; i < targets.Length; i++)
        {
            _recordChooser.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (glyph, key, onClick) = targets[i];
            var content = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = (FontFamily)Root.Resources["IconFont"],
                FontSize = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Brush)Root.Resources["IslandPrimaryText"],
            });
            content.Children.Add(new TextBlock
            {
                Text = Loc.Get(key),
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Root.Resources["IslandPrimaryText"],
            });
            var tile = new Button
            {
                Content = content,
                Height = 92,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(0),
                Background = (Brush)Root.Resources["IslandCardBrush"],
            };
            AutomationProperties.SetName(tile, Loc.Get(key));
            tile.Click += (_, _) => onClick(tile);
            Grid.SetColumn(tile, i);
            _recordChooser.Children.Add(tile);
        }

        PanelRecord.Children.Add(_recordChooser);

        // Live controls (replace the chooser while capturing).
        _recordLive = new Grid { ColumnSpacing = 14, Height = 92, Padding = new Thickness(16, 0, 12, 0), CornerRadius = new CornerRadius(14), Visibility = Visibility.Collapsed };
        _recordLive.Background = (Brush)Root.Resources["IslandCardBrush"];
        _recordLive.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _recordLive.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _recordLive.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _recordLive.Children.Add(new TextBlock
        {
            Text = "",
            FontFamily = (FontFamily)Root.Resources["IconFont"],
            FontSize = 22,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 90, 95)),
        });
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        _recordLiveTime = new TextBlock { FontSize = 26, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Brush)Root.Resources["IslandPrimaryText"] };
        _recordLiveStatus = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)Root.Resources["IslandSecondaryText"] };
        _recordLiveMic = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Visibility = Visibility.Collapsed };
        _recordLiveMic.Children.Add(new TextBlock
        {
            Text = "",
            FontFamily = (FontFamily)Root.Resources["IconFont"],
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        });
        _recordLiveMicLevel = new ProgressBar
        {
            Width = 140,
            Minimum = 0,
            Maximum = 1,
            MinHeight = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandAccentBrush"],
            Background = (Brush)Root.Resources["IslandButtonBrush"],
        };
        _recordLiveMic.Children.Add(_recordLiveMicLevel);
        info.Children.Add(_recordLiveTime);
        info.Children.Add(_recordLiveStatus);
        info.Children.Add(_recordLiveMic);
        Grid.SetColumn(info, 1);
        _recordLive.Children.Add(info);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        _recordLivePause = new Button { Style = (Style)Root.Resources["IslandMediaPrimaryButton"], Content = "" };
        _recordLivePause.Click += OnRecordingPause;
        var stop = new Button { Style = (Style)Root.Resources["IslandMediaPrimaryButton"], Content = "" };
        stop.Click += OnRecordingStop;
        SetButton(stop, "Rec_Stop");
        buttons.Children.Add(_recordLivePause);
        buttons.Children.Add(stop);
        Grid.SetColumn(buttons, 2);
        _recordLive.Children.Add(buttons);
        PanelRecord.Children.Add(_recordLive);

        // Audio choice (saved as the default).
        _recordAudio = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        Grid.SetRow(_recordAudio, 1);
        PanelRecord.Children.Add(_recordAudio);

        // Footer: shortcut hint + library.
        var footer = new Grid { VerticalAlignment = VerticalAlignment.Bottom };
        _recordHint = new TextBlock
        {
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
            Margin = new Thickness(2, 0, 120, 0),
        };
        footer.Children.Add(_recordHint);
        var library = new Button
        {
            Content = PillContent("", Loc.Get("Rec_LibraryTitle")),
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(12, 5, 12, 5),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(0),
            Background = (Brush)Root.Resources["IslandButtonBrush"],
        };
        library.Click += (_, _) =>
        {
            _interaction.Collapse();
            _recording?.ShowLibrary();
        };
        footer.Children.Add(library);
        Grid.SetRow(footer, 2);
        PanelRecord.Children.Add(footer);
    }

    private StackPanel PillContent(string glyph, string text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        panel.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = (FontFamily)Root.Resources["IconFont"],
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        });
        panel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        });
        return panel;
    }

    /// <summary>Updates the page for the current state (chooser vs live controls) and the audio selection.</summary>
    private void RefreshRecordPage()
    {
        if (_recording is null || _recordAudio is null || _recordChooser is null || _recordLive is null || _recordHint is null)
        {
            return;
        }

        var capturing = _recording.Module.State != RecordingState.Idle;
        _recordChooser.Visibility = capturing ? Visibility.Collapsed : Visibility.Visible;
        _recordLive.Visibility = capturing ? Visibility.Visible : Visibility.Collapsed;
        _recordAudio.Visibility = capturing ? Visibility.Collapsed : Visibility.Visible;

        _recordAudio.Children.Clear();
        _recordAudio.Children.Add(new TextBlock
        {
            Text = Loc.Get("Rec_Audio"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 6, 0),
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        });
        var current = _settings.Current.Recording.Audio;
        foreach (var (audio, key) in new[]
                 {
                     (CaptureAudio.System, "Rec_AudioSystem"), (CaptureAudio.Microphone, "Rec_AudioMic"),
                     (CaptureAudio.Both, "Rec_AudioBoth"), (CaptureAudio.None, "Rec_AudioNone"),
                 })
        {
            var chip = new Button
            {
                Content = new TextBlock { Text = Loc.Get(key), FontSize = 12, Foreground = (Brush)Root.Resources["IslandPrimaryText"] },
                Padding = new Thickness(12, 5, 12, 5),
                MinHeight = 0,
                CornerRadius = new CornerRadius(15),
                BorderThickness = new Thickness(0),
                Background = (Brush)Root.Resources[audio == current ? "IslandAccentSoftBrush" : "IslandButtonBrush"],
            };
            chip.Click += (_, _) =>
            {
                _settings.Update(s => s with { Recording = s.Recording with { Audio = audio } });
                RefreshRecordPage();
            };
            _recordAudio.Children.Add(chip);
        }

        var shortcut = HotkeyBindings.Get(_settings.Current.Hotkeys, HotkeyAction.Recording);
        _recordHint.Text = string.IsNullOrEmpty(shortcut) ? Loc.Get("Rec_PanelHintNoKey") : Loc.Format("Rec_PanelHint", shortcut);

        if (CurrentRecording() is { } recording)
        {
            RefreshRecordLive(recording, DurationFormatter.Format(recording.Elapsed(_time.GetUtcNow())), _recording.Module.HasMicrophone);
        }
    }

    private void RefreshRecordLive(RecordingPayload recording, string elapsed, bool hasMic)
    {
        if (_recordLiveTime is null || _recordLiveStatus is null || _recordLiveMic is null || _recordLivePause is null)
        {
            return;
        }

        var paused = recording.State == RecordingState.Paused;
        _recordLiveTime.Text = elapsed;
        _recordLiveStatus.Text = ExpandedRecStatus.Text;
        _recordLiveMic.Visibility = hasMic ? Visibility.Visible : Visibility.Collapsed;
        _recordLivePause.Content = paused ? "" : "";
        _recordLivePause.IsEnabled = recording.State != RecordingState.Stopping;
        SetButton(_recordLivePause, paused ? "Rec_Resume" : "Rec_Pause");
    }

    private void StartFromPanel(CaptureTarget target, DisplayInfo? display = null)
    {
        _interaction.Collapse();
        if (_recording is not null)
        {
            _ = _recording.StartAsync(target, display);
        }
    }

    private void ShowMonitorMenu(Button anchor)
    {
        var displays = _displays.GetDisplays();
        var menu = new MenuFlyout();
        foreach (var display in displays)
        {
            var item = new MenuFlyoutItem
            {
                Text = Loc.Format("Rec_ScreenItem", display.Index, display.Bounds.Width, display.Bounds.Height)
                       + (display.IsPrimary ? " · " + Loc.Get("Rec_Primary") : string.Empty),
            };
            item.Click += (_, _) => StartFromPanel(CaptureTarget.Monitor, display);
            menu.Items.Add(item);
        }

        menu.ShowAt(anchor);
    }
}
