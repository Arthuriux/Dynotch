using Dynotch.App.Platform;
using Dynotch.App.Platform.Browser;
using Dynotch.Core.Browser;
using Dynotch.Core.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

/// <summary>Browser downloads (spec §31): connect the optional extension and show downloads in the island.</summary>
public sealed class BrowserPage : SettingsPageBase
{
    private readonly NativeHostRegistration _registration;
    private readonly InfoBar _status = new() { IsOpen = true, IsClosable = false, Margin = new Thickness(0, 0, 0, 8) };

    public BrowserPage() : base("Section_Browser")
    {
        _registration = App.Services.GetRequiredService<NativeHostRegistration>();
        var downloads = App.Services.GetRequiredService<BrowserDownloadsModule>();

        Paragraph(Loc.Get("Browser_Intro"));
        Add(_status);
        Card("Browser_Enabled", Toggle(Current.Browser.Enabled, on => Update(s => s with { Browser = s.Browser with { Enabled = on } })));

        Header("Browser_Step1");
        Paragraph(Loc.Get("Browser_Step1_Desc"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(ActionButton("Browser_Register", () => Run(_registration.Register)));
        row.Children.Add(ActionButton("Browser_Unregister", () => Run(_registration.Unregister)));
        Add(row);

        Header("Browser_Step2");
        Paragraph(Loc.Get("Browser_Step2_Chromium"));
        var folders = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        folders.Children.Add(ActionButton("Browser_OpenChromium", () => FileOpener.Open(Path.Combine(NativeHostRegistration.ExtensionFolder, "chromium"))));
        folders.Children.Add(ActionButton("Browser_OpenFirefox", () => FileOpener.Open(Path.Combine(NativeHostRegistration.ExtensionFolder, "firefox"))));
        Add(folders);
        Paragraph(Loc.Get("Browser_Step2_Firefox"));

        Header("Rec_HeaderPrivacy");
        Paragraph(Loc.Get("Browser_PrivacyNote"));
        ShowStatus();
        // Live status: updates when a browser connects or disconnects while the page is open.
        downloads.Changed += OnChanged;
        Unloaded += (_, _) => downloads.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ShowStatus);

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Browser host registration");
        }

        ShowStatus();
    }

    private void ShowStatus()
    {
        var module = App.Services.GetRequiredService<BrowserDownloadsModule>();
        var browsers = module.ConnectedBrowsers;
        var connected = browsers.Count > 0;
        var registered = _registration.IsRegistered;
        _status.Severity = connected ? InfoBarSeverity.Success : registered ? InfoBarSeverity.Informational : InfoBarSeverity.Warning;
        _status.Message = connected
            ? Loc.Format("Browser_StatusConnected", string.Join(", ", browsers))
            : Loc.Get(registered ? "Browser_StatusRegistered" : "Browser_StatusNotRegistered");

        // Feedback for browsers that were connected earlier in this run and are not now.
        var earlier = module.LastSeen.Where(kv => !browsers.Contains(kv.Key))
            .Select(kv => Loc.Format("Browser_LastSeen", kv.Key, kv.Value.ToString("t", System.Globalization.CultureInfo.CurrentCulture)))
            .ToList();
        if (earlier.Count > 0)
        {
            _status.Message += Environment.NewLine + string.Join(Environment.NewLine, earlier);
        }

        if (!_registration.HostExists)
        {
            _status.Severity = InfoBarSeverity.Error;
            _status.Message = Loc.Get("Browser_StatusNoHost");
        }
    }
}
