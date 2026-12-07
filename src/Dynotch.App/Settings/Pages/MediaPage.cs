using Dynotch.Core.Settings;

namespace Dynotch.App.Settings.Pages;

public sealed partial class MediaPage : SettingsPageBase
{
    public MediaPage() : base("Section_Media")
    {
        var m = Current.Media;
        Header("Media_Header");
        Card("Media_Enabled", Toggle(m.Enabled, on => Update(s => s with { Media = s.Media with { Enabled = on } })), "Media_Enabled_Desc");
        Card("Media_Peek", Toggle(m.PeekOnTrackChange, on => Update(s => s with { Media = s.Media with { PeekOnTrackChange = on } })));
        Card("Media_ShowArt", Toggle(m.ShowAlbumArt, on => Update(s => s with { Media = s.Media with { ShowAlbumArt = on } })));

        if (Dynotch.Core.Installation.ProductInfo.SongRecognition)
        {
            AddSongRecognition();
        }
    }

    private void UpdateMusic(Func<MusicSettings, MusicSettings> change) => Update(s => s with { Music = change(s.Music) });
}
