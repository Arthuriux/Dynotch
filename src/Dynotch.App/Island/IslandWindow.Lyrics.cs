using Dynotch.App.Lyrics;
using Dynotch.Core.Abstractions;
using Dynotch.Core.Islands;
using Dynotch.Core.Lyrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Island;

/// <summary>Lyrics page of the panel (spec §9), opened from the media card.</summary>
public sealed partial class IslandWindow
{
    private LyricsView? _lyricsPage;

    private LyricsView CreateLyricsView(bool compact) => new(
        App.Services.GetRequiredService<LyricsModule>(),
        App.Services.GetRequiredService<IMediaProvider>(),
        _media!,
        _settings,
        _dispatcher,
        key => (Brush)Root.Resources[key],
        compact);

    private void InitializeLyrics()
    {
        SetButtonLabel(PanelLyricsButton, "Lyrics_Show");
        _lyricsPage = CreateLyricsView(compact: false);
        PanelLyrics.Children.Add(_lyricsPage);
    }

    private void OnLyricsViewClick(object sender, RoutedEventArgs e) =>
        ShowPanelView(_panelView == PanelPage.Lyrics ? PanelPage.Home : PanelPage.Lyrics);

    /// <summary>The page only follows the song while it is on screen.</summary>
    private void UpdateLyricsActivity() =>
        _lyricsPage?.SetActive(_shown == IslandPresentation.Panel && _panelView == PanelPage.Lyrics);
}
