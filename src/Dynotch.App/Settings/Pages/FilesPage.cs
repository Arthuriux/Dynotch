using Dynotch.Core.FileTray;
using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

public sealed class FilesPage : SettingsPageBase
{
    public FilesPage() : base("Section_Files")
    {
        var f = Current.FileTray;
        Header("Shelf_Header");
        Card("Shelf_Enabled", Toggle(f.Enabled, on => UpdateTray(s => s with { Enabled = on })), "Shelf_Enabled_Desc");
        Card("Shelf_Keep", Toggle(f.KeepBetweenSessions, on => UpdateTray(s => s with { KeepBetweenSessions = on })), "Shelf_Keep_Desc");
        Add(ActionButton("Shelf_Clear", () => _ = ConfirmClearAsync()));
    }

    private void UpdateTray(Func<FileTraySettings, FileTraySettings> change) =>
        Update(s => s with { FileTray = change(s.FileTray) });

    private async Task ConfirmClearAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.Get("Shelf_Clear"),
            Content = Loc.Get("Shelf_ClearConfirm"),
            PrimaryButtonText = Loc.Get("Common_Ok"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            App.Services.GetRequiredService<FileTrayModule>().Clear();
        }
    }
}
