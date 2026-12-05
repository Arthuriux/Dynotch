using Dynotch.App.Settings.Pages;
using Dynotch.Core.Localization;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace Dynotch.App.Settings;

/// <summary>Settings window: Fluent NavigationView with one entry per section (spec §41).</summary>
public sealed partial class SettingsWindow : Window
{
    private sealed record Section(string Key, string Glyph, Func<SettingsPageBase>? Factory);

    private static readonly Section[] Sections =
    [
        new("General", "", () => new GeneralPage()),
        new("Appearance", "", () => new AppearancePage()),
        new("Island", "", () => new IslandPage()),
        new("Widgets", "", () => new WidgetsPage()),
        new("Media", "", () => new MediaPage()),
        new("Lyrics", "", () => new LyricsPage()),
        new("Notifications", "", () => new NotificationsPage()),
        new("Clipboard", "", () => new ClipboardPage()),
        new("Files", "", () => new FilesPage()),
        new("Recording", "", () => new RecordingPage()),
        new("ScreenSearch", "", () => new ScreenSearchPage()),
        new("QuickLaunch", "", () => new QuickLaunchPage()),
        new("Timers","", () => new TimersPage()),
        new("Audio", "", () => new AudioPage()),
        new("Bluetooth", "", () => new BluetoothPage()),
        new("SystemMonitor", "", () => new SystemMonitorPage()),
        new("Phone", "", () => new PhonePage()),
        new("Browser", "", () => new BrowserPage()),
        new("Discord", "", () => new DiscordPage()),
        new("Privacy", "", () => new PrivacyPage()),
        new("Shortcuts", "", () => new ShortcutsPage()),
        new("Advanced", "", () => new AdvancedPage()),
        new("About", "", () => new AboutPage()),
    ];

    public SettingsWindow(string? initialSection = null)
    {
        InitializeComponent();
        Title = Loc.Get("Settings_Title");
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);

        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
        }
        else if (DesktopAcrylicController.IsSupported())
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }
        else
        {
            RootGrid.Background = (Brush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"];
        }

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Dynotch.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        var scale = Platform.Native.GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new SizeInt32((int)(1040 * scale), (int)(720 * scale)));

        foreach (var section in Sections)
        {
            Nav.MenuItems.Add(new NavigationViewItem
            {
                Content = Loc.Get($"Section_{section.Key}"),
                Icon = new FontIcon { Glyph = section.Glyph },
                Tag = section,
            });
        }

        var index = Array.FindIndex(Sections, s => string.Equals(s.Key, initialSection, StringComparison.OrdinalIgnoreCase));
        Nav.SelectedItem = Nav.MenuItems[Math.Max(0, index)];

        // Closing only hides the window (spec §48): WinUI keeps some native memory for every window it creates, so the
        // settings window is created once and reused. Its page is dropped while hidden so that memory can be reclaimed.
        AppWindow.Closing += (_, e) =>
        {
            if (AllowClose)
            {
                return;
            }

            e.Cancel = true;
            AppWindow.Hide();
            Nav.Content = null;
            IsHidden = true;
            Hidden?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Set on app shutdown so the window really closes.</summary>
    public bool AllowClose { get; set; }

    public bool IsHidden { get; private set; }

    /// <summary>Raised when the user closes (hides) the window.</summary>
    public event EventHandler? Hidden;

    /// <summary>Shows the window again (reused), on <paramref name="section"/> or the last section.</summary>
    public void Present(string? section)
    {
        if (section is not null)
        {
            ShowSection(section);
        }

        if (IsHidden && Nav.SelectedItem is NavigationViewItem { Tag: Section current } && Nav.Content is null)
        {
            Show(current);
        }

        IsHidden = false;
        AppWindow.Show();
    }

    /// <summary>Navigates an already open window to a section (e.g. "Widgets").</summary>
    public void ShowSection(string section)
    {
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag is Section s && string.Equals(s.Key, section, StringComparison.OrdinalIgnoreCase))
            {
                Nav.SelectedItem = item;
                return;
            }
        }
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: Section section })
        {
            Show(section);
        }
    }

    private void Show(Section section)
    {
        try
        {
            var page = section.Factory?.Invoke() ?? new PlaceholderPage(section.Key);
            page.ReloadRequested += (_, _) => Show(section);
            Nav.Content = page;
        }
        catch (Exception ex)
        {
            // A broken page must not take the settings window down.
            App.LogUnexpected(ex, $"Settings page {section.Key}");
            Nav.Content = new PlaceholderPage(section.Key);
        }
    }
}
