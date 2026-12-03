using Dynotch.App.Platform;
using Dynotch.App.ScreenSearch;
using Dynotch.Core.Hotkeys;
using Dynotch.Core.Localization;
using Dynotch.Core.ScreenSearch;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Dynotch.App.Settings.Pages;

/// <summary>Screen search (spec §15): OCR language, image folder and web search engine.</summary>
public sealed class ScreenSearchPage : SettingsPageBase
{
    private readonly TextBlock _folder = new() { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320, VerticalAlignment = VerticalAlignment.Center };

    public ScreenSearchPage() : base("Section_ScreenSearch")
    {
        var s = Current.ScreenSearch;
        var shortcut = HotkeyBindings.Get(Current.Hotkeys, HotkeyAction.ScreenSearch);
        Paragraph(string.IsNullOrEmpty(shortcut) ? Loc.Get("Search_Intro") : Loc.Format("Search_IntroShortcut", shortcut));
        Add(ActionButton("Search_TryNow", () => _ = App.Services.GetRequiredService<ScreenSearchController>().StartAsync()));

        Header("Search_HeaderOcr");
        var languages = new List<(string Tag, string Name)> { (string.Empty, Loc.Get("Search_LanguageAuto")) };
        languages.AddRange(App.Services.GetRequiredService<IOcrProvider>().AvailableLanguages);
        Card("Search_Language", Combo(languages.Select(l => (l.Tag, l.Name)), s.OcrLanguage,
            tag => UpdateSearch(x => x with { OcrLanguage = tag })), "Search_Language_Desc");

        Header("Search_HeaderActions");
        Card("Search_Engine", Combo(new[]
        {
            (WebSearchEngine.Bing, "Bing"), (WebSearchEngine.Google, "Google"), (WebSearchEngine.DuckDuckGo, "DuckDuckGo"),
        }, s.SearchEngine, e => UpdateSearch(x => x with { SearchEngine = e })), "Search_Engine_Desc");
        var folderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        folderRow.Children.Add(_folder);
        folderRow.Children.Add(ActionButton("Rec_ChangeFolder", () => _ = PickFolderAsync()));
        folderRow.Children.Add(ActionButton("Rec_ResetFolder", () =>
        {
            UpdateSearch(x => x with { SaveFolder = string.Empty });
            ShowFolder();
        }));
        Card("Search_Folder", folderRow);
        ShowFolder();

        Header("Rec_HeaderPrivacy");
        Paragraph(Loc.Get("Search_PrivacyNote"));
    }

    private void ShowFolder()
    {
        var folder = App.Services.GetRequiredService<ScreenSearchController>().SaveFolder;
        _folder.Text = folder;
        ToolTipService.SetToolTip(_folder, folder);
    }

    private async Task PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            picker.FileTypeFilter.Add("*");
            var window = XamlRoot?.ContentIslandEnvironment?.AppWindowId is { } id ? Microsoft.UI.Win32Interop.GetWindowFromWindowId(id) : 0;
            WinRT.Interop.InitializeWithWindow.Initialize(picker, window);
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null)
            {
                UpdateSearch(x => x with { SaveFolder = folder.Path });
                ShowFolder();
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Pick screen search folder");
        }
    }

    private void UpdateSearch(Func<ScreenSearchSettings, ScreenSearchSettings> change) =>
        Update(x => x with { ScreenSearch = change(x.ScreenSearch) });
}
