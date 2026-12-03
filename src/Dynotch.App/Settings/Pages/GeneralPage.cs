using System.Globalization;
using Dynotch.App.Platform;
using Dynotch.Core.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Dynotch.App.Settings.Pages;

public sealed class GeneralPage : SettingsPageBase
{
    private readonly InfoBar _status = new() { IsOpen = false, IsClosable = true, Margin = new Thickness(0, 8, 0, 0) };

    public GeneralPage() : base("Section_General")
    {
        var startup = App.Services.GetRequiredService<StartupRegistration>();

        Header("General_Startup");
        Card("General_StartWithWindows", Toggle(SafeIsEnabled(startup), on =>
        {
            try
            {
                startup.SetEnabled(on);
                Update(s => s with { General = s.General with { StartWithWindows = on } });
            }
            catch (Exception ex)
            {
                App.LogUnexpected(ex, "Start with Windows");
            }
        }), "General_StartWithWindows_Desc");

        Header("General_Language");
        var languages = new List<(string, string)> { (string.Empty, Loc.Get("General_LanguageSystem")) };
        languages.AddRange(Loc.SupportedLanguages.Select(tag => (tag, CultureInfo.GetCultureInfo(tag).NativeName)));
        Card("General_Language", Combo(languages, Current.General.Language,
            tag => Update(s => s with { General = s.General with { Language = tag } })), "General_LanguageRestart");

        var updates = Toggle(false, _ => { });
        updates.IsEnabled = false; // Opt-in online feature, not implemented yet (spec §43).
        Card("General_Updates", updates, "General_Updates_Desc");

        Header("General_Backup");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(ActionButton("General_Export", () => _ = ExportAsync()));
        actions.Children.Add(ActionButton("General_Import", () => _ = ImportAsync()));
        actions.Children.Add(ActionButton("General_Reset", () => _ = ResetAsync()));
        Add(actions);
        Add(_status);
    }

    private static bool SafeIsEnabled(StartupRegistration startup)
    {
        try
        {
            return startup.IsEnabled();
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Read startup registration");
            return false;
        }
    }

    private nint OwnerHwnd => XamlRoot?.ContentIslandEnvironment?.AppWindowId is { } id
        ? Microsoft.UI.Win32Interop.GetWindowFromWindowId(id)
        : 0;

    private async Task ExportAsync()
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = "dynotch-settings" };
            picker.FileTypeChoices.Add("JSON", [".json"]);
            InitializeWithWindow.Initialize(picker, OwnerHwnd);
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            await File.WriteAllTextAsync(file.Path, Settings.Export());
            ShowStatus(InfoBarSeverity.Success, "General_ExportOk");
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Export settings");
        }
    }

    private async Task ImportAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            InitializeWithWindow.Initialize(picker, OwnerHwnd);
            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            var info = new FileInfo(file.Path);
            // Settings documents are tiny; refuse anything suspiciously large.
            var ok = info.Length < 256 * 1024 && Settings.Import(await File.ReadAllTextAsync(file.Path));
            if (ok)
            {
                RequestReload();
            }
            else
            {
                ShowStatus(InfoBarSeverity.Error, "General_ImportFailed");
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Import settings");
            ShowStatus(InfoBarSeverity.Error, "General_ImportFailed");
        }
    }

    private async Task ResetAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.Get("General_Reset"),
            Content = Loc.Get("General_ResetConfirm"),
            PrimaryButtonText = Loc.Get("Common_Ok"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            Settings.ResetToDefaults();
            RequestReload();
        }
    }

    private void ShowStatus(InfoBarSeverity severity, string key)
    {
        _status.Severity = severity;
        _status.Message = Loc.Get(key);
        _status.IsOpen = true;
    }
}
