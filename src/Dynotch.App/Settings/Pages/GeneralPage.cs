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

        AddUpdates();

        Header("General_Backup");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(ActionButton("General_Export", () => _ = ExportAsync()));
        actions.Children.Add(ActionButton("General_Import", () => _ = ImportAsync()));
        actions.Children.Add(ActionButton("General_Reset", () => _ = ResetAsync()));
        Add(actions);
        Add(_status);
    }

    // ------------------------------------------------------------------ updates (spec §43)

    private readonly TextBlock _updateText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 0, 0) };
    private readonly ProgressBar _updateProgress = new() { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
    private Button _updateCheck = null!;
    private Button _updateInstall = null!;
    private HyperlinkButton _updateNotes = null!;
    private Dynotch.Core.Updates.UpdateModule _updates = null!;

    private void AddUpdates()
    {
        _updates = App.Services.GetRequiredService<Dynotch.Core.Updates.UpdateModule>();
        Header("General_UpdatesHeader");
        Card("General_Updates", Toggle(Current.General.CheckForUpdates,
            on => Update(s => s with { General = s.General with { CheckForUpdates = on } })), "General_Updates_Desc");

        _updateCheck = ActionButton("Update_CheckNow", () => _ = _updates.CheckAsync());
        _updateInstall = new Button { Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        _updateInstall.Click += (_, _) => _ = InstallAsync();
        _updateNotes = new HyperlinkButton { Content = Loc.Get("Update_Notes") };
        _updateNotes.Click += (_, _) =>
        {
            if (_updates.Available is { } release)
            {
                _ = Windows.System.Launcher.LaunchUriAsync(new Uri(release.PageUrl));
            }
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_updateCheck);
        buttons.Children.Add(_updateInstall);
        buttons.Children.Add(_updateNotes);
        Add(_updateText);
        Add(_updateProgress);
        Add(buttons);

        ShowUpdateState();
        _updates.Changed += OnUpdatesChanged;
        Unloaded += (_, _) => _updates.Changed -= OnUpdatesChanged;
    }

    private void OnUpdatesChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ShowUpdateState);

    private void ShowUpdateState()
    {
        var u = _updates;
        var current = u.Current.ToString(3);
        var latest = u.Available?.Version.ToString(3) ?? string.Empty;
        _updateText.Text = u.State switch
        {
            Dynotch.Core.Updates.UpdateState.Checking => Loc.Get("Update_Checking"),
            Dynotch.Core.Updates.UpdateState.UpToDate => Loc.Format("Update_UpToDate", current),
            Dynotch.Core.Updates.UpdateState.Available => u.Available!.CanInstall
                ? Loc.Format("Update_Available", latest, current)
                : Loc.Format("Update_AvailableNoInstaller", latest, current),
            Dynotch.Core.Updates.UpdateState.Downloading => Loc.Format("Update_Downloading", latest, (int)Math.Round(u.Progress * 100)),
            Dynotch.Core.Updates.UpdateState.ReadyToInstall => Loc.Format("Update_Ready", latest),
            Dynotch.Core.Updates.UpdateState.Failed => Loc.Get("Update_Failed"),
            _ => Loc.Format("Update_Idle", current),
        };

        if (u.State is not (Dynotch.Core.Updates.UpdateState.Checking or Dynotch.Core.Updates.UpdateState.Downloading)
            && Current.General.UpdateCheckedAt is { } at)
        {
            _updateText.Text += " " + Loc.Format("Update_LastChecked", at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
        }

        var busy = u.State is Dynotch.Core.Updates.UpdateState.Checking or Dynotch.Core.Updates.UpdateState.Downloading;
        _updateCheck.IsEnabled = !busy;
        _updateProgress.Visibility = u.State == Dynotch.Core.Updates.UpdateState.Downloading ? Visibility.Visible : Visibility.Collapsed;
        _updateProgress.Value = u.Progress;
        _updateNotes.Visibility = u.Available is not null ? Visibility.Visible : Visibility.Collapsed;
        var installable = u.Available is { CanInstall: true }
                          && u.State is Dynotch.Core.Updates.UpdateState.Available or Dynotch.Core.Updates.UpdateState.ReadyToInstall
                              or Dynotch.Core.Updates.UpdateState.Failed;
        _updateInstall.Visibility = installable ? Visibility.Visible : Visibility.Collapsed;
        _updateInstall.Content = Loc.Get(u.State == Dynotch.Core.Updates.UpdateState.ReadyToInstall ? "Update_Install" : "Update_Download");
    }

    /// <summary>Downloads (if needed) and verifies the installer, then runs it; the installer asks before updating and closes Dynotch itself.</summary>
    private async Task InstallAsync()
    {
        try
        {
            if (await _updates.DownloadAsync() is not { } installer)
            {
                return; // the page shows the failure
            }

            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(installer)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(installer)!, // never the install folder it replaces
            });
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Update install");
            _status.Severity = InfoBarSeverity.Error;
            _status.Message = Loc.Get("Update_Failed");
            _status.IsOpen = true;
        }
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
