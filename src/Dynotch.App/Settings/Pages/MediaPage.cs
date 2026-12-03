using Dynotch.Core.Localization;
using Dynotch.Core.Music;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

public sealed class MediaPage : SettingsPageBase
{
    public MediaPage() : base("Section_Media")
    {
        var m = Current.Media;
        Header("Media_Header");
        Card("Media_Enabled", Toggle(m.Enabled, on => Update(s => s with { Media = s.Media with { Enabled = on } })), "Media_Enabled_Desc");
        Card("Media_Peek", Toggle(m.PeekOnTrackChange, on => Update(s => s with { Media = s.Media with { PeekOnTrackChange = on } })));
        Card("Media_ShowArt", Toggle(m.ShowAlbumArt, on => Update(s => s with { Media = s.Media with { ShowAlbumArt = on } })));

        // Song recognition (spec §10).
        var music = Current.Music;
        var secrets = App.Services.GetRequiredService<ISecretStore>();
        Header("Music_Header");
        Paragraph(Loc.Get("Music_Intro"));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(ActionButton("Music_Identify", () => _ = App.Services.GetRequiredService<SongRecognitionModule>().IdentifyAsync()));
        buttons.Children.Add(ActionButton("Music_OpenHistory", () => App.Current.ShowSongs()));
        Add(buttons);
        Card("Music_UseMediaSession", Toggle(music.UseMediaSession, on => UpdateMusic(x => x with { UseMediaSession = on })), "Music_UseMediaSession_Desc");
        Card("Music_KeepHistory", Toggle(music.KeepHistory, on => UpdateMusic(x => x with { KeepHistory = on })));

        Header("Music_OnlineHeader");
        Add(new InfoBar
        {
            IsOpen = true,
            IsClosable = false,
            Severity = InfoBarSeverity.Warning,
            Message = Loc.Get("Music_Online_Desc"),
        });
        Card("Music_Online", Toggle(music.OnlineProvider == AudDProvider.ProviderId,
            on => UpdateMusic(x => x with { OnlineProvider = on ? AudDProvider.ProviderId : string.Empty })));
        var token = new PasswordBox { Width = 260, Password = secrets.Get(AudDProvider.TokenSecret) ?? string.Empty, PlaceholderText = Loc.Get("Music_TokenPlaceholder") };
        token.LostFocus += (_, _) =>
        {
            try
            {
                secrets.Set(AudDProvider.TokenSecret, token.Password);
            }
            catch (Exception ex)
            {
                App.LogUnexpected(ex, "Save AudD token");
            }
        };
        Card("Music_Token", token, "Music_Token_Desc");
        Add(new HyperlinkButton { Content = Loc.Get("Music_GetToken"), NavigateUri = new Uri("https://dashboard.audd.io/"), Margin = new Thickness(0, 0, 0, 4) });
        Card("Music_ListenSeconds", Combo(new[] { 5, 8, 12, 15 }.Select(s => (s, Loc.Format("Mon_Seconds", s))), music.ListenSeconds,
            s => UpdateMusic(x => x with { ListenSeconds = s })), "Music_ListenSeconds_Desc");
    }

    private void UpdateMusic(Func<MusicSettings, MusicSettings> change) => Update(s => s with { Music = change(s.Music) });
}
