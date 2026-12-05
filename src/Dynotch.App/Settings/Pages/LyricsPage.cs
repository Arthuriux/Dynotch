using Dynotch.Core.Localization;
using Dynotch.Core.Lyrics;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Dynotch.App.Settings.Pages;

/// <summary>Synced lyrics (spec §9): sources, look and the pinned widget.</summary>
public sealed class LyricsPage : SettingsPageBase
{
    private readonly TextBlock _folder = new() { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320, VerticalAlignment = VerticalAlignment.Center };

    public LyricsPage() : base("Section_Lyrics")
    {
        var l = Current.Lyrics;
        Header("Lyrics_Header");
        Paragraph(Loc.Get("Lyrics_Intro"));
        Card("Lyrics_Enabled", Toggle(l.Enabled, on => UpdateLyrics(x => x with { Enabled = on })));

        Header("Lyrics_SourcesHeader");
        var folderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        folderRow.Children.Add(_folder);
        folderRow.Children.Add(ActionButton("Rec_ChangeFolder", () => _ = PickFolderAsync()));
        folderRow.Children.Add(ActionButton("Rec_ResetFolder", () =>
        {
            UpdateLyrics(x => x with { LocalFolder = string.Empty });
            ShowFolder();
        }));
        Card("Lyrics_Folder", folderRow, "Lyrics_Folder_Desc");
        ShowFolder();
        Add(new InfoBar
        {
            IsOpen = true,
            IsClosable = false,
            Severity = InfoBarSeverity.Warning,
            Message = Loc.Get("Lyrics_Online_Desc"),
        });
        Card("Lyrics_Online", Toggle(l.OnlineProvider, on => UpdateLyrics(x => x with { OnlineProvider = on })));
        Add(ActionButton("Lyrics_Reload", () => App.Services.GetRequiredService<LyricsModule>().Reload()));

        Header("Lyrics_LookHeader");
        Card("Lyrics_FontSize", SliderFor(12, 28, 1, l.FontSize, v => UpdateLyrics(x => x with { FontSize = v })));
        Card("Lyrics_Alignment", Combo(new[]
        {
            (LyricsAlignment.Left, Loc.Get("Lyrics_AlignLeft")),
            (LyricsAlignment.Center, Loc.Get("Lyrics_AlignCenter")),
            (LyricsAlignment.Right, Loc.Get("Lyrics_AlignRight")),
        }, l.Alignment, a => UpdateLyrics(x => x with { Alignment = a })));
        Card("Lyrics_DynamicBackground", Toggle(l.DynamicBackground, on => UpdateLyrics(x => x with { DynamicBackground = on })), "Lyrics_DynamicBackground_Desc");
        Paragraph(Loc.Get("Lyrics_WidgetHint"));
    }

    private void ShowFolder()
    {
        var folder = string.IsNullOrEmpty(Current.Lyrics.LocalFolder) ? LocalLrcProvider.DefaultFolder : Current.Lyrics.LocalFolder;
        _folder.Text = folder;
        ToolTipService.SetToolTip(_folder, folder);
    }

    private async Task PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
            picker.FileTypeFilter.Add("*");
            var window = XamlRoot?.ContentIslandEnvironment?.AppWindowId is { } id ? Microsoft.UI.Win32Interop.GetWindowFromWindowId(id) : 0;
            WinRT.Interop.InitializeWithWindow.Initialize(picker, window);
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null)
            {
                UpdateLyrics(x => x with { LocalFolder = folder.Path });
                ShowFolder();
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Pick lyrics folder");
        }
    }

    private void UpdateLyrics(Func<LyricsSettings, LyricsSettings> change) => Update(x => x with { Lyrics = change(x.Lyrics) });
}
