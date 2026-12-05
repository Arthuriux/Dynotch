using Dynotch.Core.Abstractions;
using Dynotch.Core.Localization;
using Dynotch.Core.Lyrics;
using Dynotch.Core.Media;
using Dynotch.Core.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace Dynotch.App.Lyrics;

/// <summary>
/// Synced lyrics (spec §9). Full mode (panel page): every line, the active one highlighted and kept centered
/// (karaoke scrolling); scrolling by hand pauses the auto-scroll for a few seconds; clicking a line seeks there.
/// Lyrics with word timing (enhanced LRC) light up word by word on the active line.
/// Compact mode (widget): previous, current and next line. Work happens only while active, and the only timer is a
/// one-shot set to the next line (or word) change, so nothing runs in between.
/// </summary>
internal sealed class LyricsView : Grid
{
    private static readonly TimeSpan ManualScrollPause = TimeSpan.FromSeconds(4);

    private readonly LyricsModule _lyrics;
    private readonly IMediaProvider _media;
    private readonly MediaModule _mediaControl;
    private readonly SettingsService _settings;
    private readonly DispatcherQueue _dispatcher;
    private readonly Func<string, Brush> _brush;
    private readonly bool _compact;
    private readonly DispatcherQueueTimer _lineTimer;

    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.WrapWholeWords, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
    private readonly ScrollViewer _scroller = new() { HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    private readonly StackPanel _lines = new() { Spacing = 6, Padding = new Thickness(4, 40, 4, 40) };
    private readonly TextBlock[] _compactLines = new TextBlock[3];

    private LyricsDocument? _shownDocument;
    private int _active = -2;
    private int _activeWord = -2;
    private DateTimeOffset _manualScrollUntil;
    private string? _artKey;
    private bool _activeView;

    public LyricsView(LyricsModule lyrics, IMediaProvider media, MediaModule mediaControl, SettingsService settings, DispatcherQueue dispatcher, Func<string, Brush> brush, bool compact)
    {
        _lyrics = lyrics;
        _media = media;
        _mediaControl = mediaControl;
        _settings = settings;
        _dispatcher = dispatcher;
        _brush = brush;
        _compact = compact;
        _lineTimer = dispatcher.CreateTimer();
        _lineTimer.IsRepeating = false;
        _lineTimer.Tick += (_, _) => UpdateActiveLine();

        CornerRadius = new CornerRadius(compact ? 0 : 14);
        Padding = new Thickness(compact ? 4 : 12, compact ? 2 : 8, compact ? 4 : 12, compact ? 2 : 8);
        _status.Foreground = brush("IslandSecondaryText");
        AutomationProperties.SetName(this, Loc.Get("Section_Lyrics"));

        if (compact)
        {
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
            for (var i = 0; i < 3; i++)
            {
                _compactLines[i] = new TextBlock { TextWrapping = TextWrapping.WrapWholeWords, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
                stack.Children.Add(_compactLines[i]);
            }

            Children.Add(stack);
        }
        else
        {
            _scroller.Content = _lines;
            _scroller.DirectManipulationStarted += (_, _) => _manualScrollUntil = DateTimeOffset.Now + ManualScrollPause;
            _scroller.AddHandler(PointerWheelChangedEvent, new PointerEventHandler((_, _) => _manualScrollUntil = DateTimeOffset.Now + ManualScrollPause), handledEventsToo: true);
            Children.Add(_scroller);
        }

        Children.Add(_status);
    }

    /// <summary>Starts or stops listening (visible page / widget).</summary>
    public void SetActive(bool active)
    {
        if (active == _activeView)
        {
            return;
        }

        _activeView = active;
        if (active)
        {
            _lyrics.Changed += OnLyricsChanged;
            _media.Changed += OnMediaChanged;
            _settings.Changed += OnSettingsChanged;
            Rebuild();
        }
        else
        {
            _lyrics.Changed -= OnLyricsChanged;
            _media.Changed -= OnMediaChanged;
            _settings.Changed -= OnSettingsChanged;
            _lineTimer.Stop();
        }
    }

    private void OnLyricsChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(Rebuild);

    private void OnMediaChanged(object? sender, MediaSnapshot? e) => _dispatcher.TryEnqueue(() =>
    {
        UpdateBackground();
        UpdateActiveLine();
    });

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Lyrics != e.Current.Lyrics)
        {
            _dispatcher.TryEnqueue(() =>
            {
                _shownDocument = null;
                _artKey = null;
                Rebuild();
            });
        }
    }

    private void Rebuild()
    {
        if (!_activeView)
        {
            return;
        }

        var document = _lyrics.State == LyricsState.Found ? _lyrics.Current : null;
        _status.Text = _lyrics.State switch
        {
            LyricsState.Off => Loc.Get("Lyrics_Off"),
            LyricsState.Idle => Loc.Get("Lyrics_NothingPlaying"),
            LyricsState.Loading => Loc.Get("Lyrics_Searching"),
            LyricsState.NotFound => Loc.Get(_settings.Current.Lyrics.OnlineProvider ? "Lyrics_NotFound" : "Lyrics_NotFoundOffline"),
            _ => string.Empty,
        };
        _status.Visibility = document is null ? Visibility.Visible : Visibility.Collapsed;
        _scroller.Visibility = document is null ? Visibility.Collapsed : Visibility.Visible;

        if (!ReferenceEquals(document, _shownDocument))
        {
            _shownDocument = document;
            _active = -2;
            _activeWord = -2;
            if (!_compact)
            {
                BuildLines(document);
            }
        }

        UpdateBackground();
        UpdateActiveLine();
    }

    private void BuildLines(LyricsDocument? document)
    {
        _lines.Children.Clear();
        if (document is null)
        {
            return;
        }

        var settings = _settings.Current.Lyrics;
        for (var i = 0; i < document.Lines.Count; i++)
        {
            var line = document.Lines[i];
            var block = new TextBlock
            {
                Text = line.Text.Length == 0 ? "♪" : line.Text,
                TextWrapping = TextWrapping.WrapWholeWords,
                TextAlignment = Align(settings.Alignment),
                FontSize = settings.FontSize * 0.85,
                Foreground = _brush("IslandSecondaryText"),
            };
            var host = new Border { Child = block, Padding = new Thickness(6, 3, 6, 3), CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            if (document.Synced && line.Time is { } time)
            {
                AutomationProperties.SetName(host, line.Text);
                host.Tapped += (_, e) =>
                {
                    e.Handled = true; // don't toggle the panel
                    if (_media.Current?.Can(MediaCapabilities.Seek) == true)
                    {
                        _manualScrollUntil = default;
                        _ = _mediaControl.SeekAsync(time);
                    }
                };
            }

            _lines.Children.Add(host);
        }
    }

    private void UpdateActiveLine()
    {
        _lineTimer.Stop();
        var document = _shownDocument;
        var snapshot = _media.Current;
        if (!_activeView || document is null)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var position = snapshot?.EstimatePosition(now) ?? TimeSpan.Zero;
        var index = document.IndexAt(position);

        var word = index >= 0 ? document.Lines[index].WordIndexAt(position) : -1;
        if (_compact)
        {
            ShowCompact(document, index, word);
        }
        else
        {
            if (index != _active)
            {
                Highlight(index);
                _activeWord = -2;
            }

            if (index >= 0 && word != _activeWord && document.Lines[index].Words is { } words)
            {
                SingWords((TextBlock)((Border)_lines.Children[index]).Child, words, word);
            }
        }

        _active = index;
        _activeWord = word;

        // Wake up exactly at the next line while playing; nothing to do while paused.
        if (snapshot?.IsPlaying == true && document.NextChangeAfter(position) is { } next)
        {
            var rate = snapshot.PlaybackRate > 0 && double.IsFinite(snapshot.PlaybackRate) ? snapshot.PlaybackRate : 1.0;
            var wait = TimeSpan.FromTicks((long)((next - position).Ticks / rate));
            _lineTimer.Interval = wait < TimeSpan.FromMilliseconds(30) ? TimeSpan.FromMilliseconds(30) : wait;
            _lineTimer.Start();
        }
    }

    private void Highlight(int index)
    {
        var settings = _settings.Current.Lyrics;
        for (var i = 0; i < _lines.Children.Count; i++)
        {
            var block = (TextBlock)((Border)_lines.Children[i]).Child;
            var isActive = i == index;
            if (i == _active && !isActive && _shownDocument!.Lines[i].Words is not null)
            {
                block.Text = _shownDocument.Lines[i].Text; // drop the karaoke colors of the line that ended
            }

            block.FontSize = isActive ? settings.FontSize : settings.FontSize * 0.85;
            block.FontWeight = isActive ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            block.Foreground = _brush(isActive ? "IslandPrimaryText" : "IslandSecondaryText");
            block.Opacity = _shownDocument!.Synced && !isActive ? (i < index ? 0.55 : 0.8) : 1;
        }

        if (index >= 0 && DateTimeOffset.Now >= _manualScrollUntil)
        {
            var target = _lines.Children[index] as FrameworkElement;
            _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () => CenterOn(target));
        }
    }

    private void CenterOn(FrameworkElement? element)
    {
        if (element is null || _scroller.ViewportHeight <= 0)
        {
            return;
        }

        var top = element.TransformToVisual(_lines).TransformPoint(new Point(0, 0)).Y;
        var offset = Math.Max(0, top - ((_scroller.ViewportHeight - element.ActualHeight) / 2));
        _scroller.ChangeView(null, offset, null, disableAnimation: _settings.Current.Animation.ReduceMotion || Platform.SystemAccessibility.AnimationsOff);
    }

    /// <summary>
    /// Karaoke (spec §9): words already sung take the primary color, the rest stay dimmed. Rebuilt once per word,
    /// from the same one-shot timer, so nothing runs between words.
    /// </summary>
    private void SingWords(TextBlock block, IReadOnlyList<LyricWord> words, int sung)
    {
        block.Inlines.Clear();
        var done = _brush("IslandPrimaryText");
        var pending = _brush("IslandSecondaryText");
        for (var i = 0; i < words.Count; i++)
        {
            block.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = words[i].Text, Foreground = i <= sung ? done : pending });
        }
    }

    private void ShowCompact(LyricsDocument document, int index, int word)
    {
        var settings = _settings.Current.Lyrics;
        // Unsynced lyrics: the first lines. Synced: previous, current, next.
        var center = document.Synced ? index : 1;
        for (var k = 0; k < 3; k++)
        {
            var i = center - 1 + k;
            var block = _compactLines[k];
            var text = i >= 0 && i < document.Lines.Count ? document.Lines[i].Text : string.Empty;
            block.Text = i == index && text.Length == 0 ? "♪" : text;
            block.TextAlignment = Align(settings.Alignment);
            var isActive = k == 1 && (index >= 0 || !document.Synced);
            block.FontSize = isActive ? 15 : 11.5;
            block.FontWeight = isActive ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            block.Foreground = _brush(isActive ? "IslandPrimaryText" : "IslandSecondaryText");
            if (isActive && document.Synced && document.Lines[index].Words is { } words)
            {
                SingWords(block, words, word);
            }
        }
    }

    private async void UpdateBackground()
    {
        var snapshot = _media.Current;
        var enabled = _settings.Current.Lyrics.DynamicBackground && _shownDocument is not null;
        var key = enabled ? snapshot?.TrackKey : null;
        if (key == _artKey)
        {
            return;
        }

        _artKey = key;
        var color = enabled ? await ArtColors.DominantAsync(snapshot?.Thumbnail) : null;
        if (_artKey != key)
        {
            return; // the track changed while decoding
        }

        // Same strength for every song; covers without a clear color keep the theme background.
        var tint = color is { } c ? LyricsTint.From(new Dynotch.Core.Themes.ThemeColor(255, c.R, c.G, c.B)) : null;
        Background = tint is { } t ? Tint(Color.FromArgb(255, t.R, t.G, t.B)) : null;
    }

    /// <summary>A soft vertical gradient of the cover color, translucent so the island theme still shows through.</summary>
    private static Brush Tint(Color c)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(200, c.R, c.G, c.B), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(120, c.R, c.G, c.B), Offset = 1 });
        return brush;
    }

    private static TextAlignment Align(LyricsAlignment alignment) => alignment switch
    {
        LyricsAlignment.Left => TextAlignment.Left,
        LyricsAlignment.Right => TextAlignment.Right,
        _ => TextAlignment.Center,
    };
}
