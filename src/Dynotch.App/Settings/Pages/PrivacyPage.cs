using System.Globalization;
using Dynotch.App.Platform;
using Dynotch.Core.Clipboard;
using Dynotch.Core.FileTray;
using Dynotch.Core.Localization;
using Dynotch.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Settings.Pages;

/// <summary>Privacy (spec §43): guarantees, online features, local storage and data deletion.</summary>
public sealed class PrivacyPage : SettingsPageBase
{
    private readonly AppPaths _paths;
    private readonly InfoBar _status = new() { IsOpen = false, Severity = InfoBarSeverity.Success, IsClosable = true, Margin = new Thickness(0, 8, 0, 0) };

    public PrivacyPage() : base("Section_Privacy")
    {
        _paths = App.Services.GetRequiredService<AppPaths>();

        Header("Priv_Promise");
        foreach (var key in new[] { "Priv_NoAnalytics", "Priv_NoAds", "Priv_NoAccount", "Priv_NoUpload", "Priv_NoKeylog", "Priv_NoCapture" })
        {
            Add(Check(Loc.Get(key)));
        }

        Header("Privacy_Indicators");
        var indicators = Current.Privacy;
        Card("Privacy_Enabled", Toggle(indicators.Enabled, on => Update(s => s with { Privacy = s.Privacy with { Enabled = on } })), "Privacy_Enabled_Desc");
        Card("Privacy_Peek", Toggle(indicators.PeekOnStart, on => Update(s => s with { Privacy = s.Privacy with { PeekOnStart = on } })), "Privacy_Peek_Desc");

        Header("Priv_Online");
        Paragraph(Loc.Get("Priv_OnlineNone"));

        Header("Priv_Storage");
        // The SQLite database plus its write-ahead journal files.
        Card("Priv_Database", Info(FormatBytes(Size(_paths.Database) + Size(_paths.Database + "-wal") + Size(_paths.Database + "-shm"))));
        var (imageCount, imageBytes) = Folder(_paths.ClipboardImages, "*.png");
        Card("Priv_ClipboardImages", Info(Loc.Format("Priv_Items", imageCount, FormatBytes(imageBytes))));
        var (logCount, logBytes) = Folder(_paths.Logs, "dynotch-*.log");
        Card("Priv_Logs", Info(Loc.Format("Priv_Items", logCount, FormatBytes(logBytes))));
        Add(ActionButton("Advanced_OpenData", () => FileOpener.Open(_paths.Root)));

        Header("Priv_Delete");
        var actions = new StackPanel { Spacing = 8 };
        actions.Children.Add(ActionButton("Priv_ClearClipboard", () => _ = ConfirmAsync("Priv_ClearClipboard", "Priv_ClearClipboardConfirm",
            () => App.Services.GetRequiredService<ClipboardModule>().Clear(includePinned: true))));
        actions.Children.Add(ActionButton("Priv_ClearTray", () =>
        {
            App.Services.GetRequiredService<FileTrayModule>().Clear();
            Done();
        }));
        actions.Children.Add(ActionButton("Priv_ClearLogs", () => _ = ConfirmAsync("Priv_ClearLogs", "Priv_ClearLogsConfirm",
            () => App.Services.GetRequiredService<DiagnosticsExporter>().DeleteLogs())));
        Add(actions);
        Add(_status);
    }

    private static FrameworkElement Check(string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(2, 3, 0, 3) };
        row.Children.Add(new FontIcon { Glyph = "", FontSize = 14, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 108, 203, 95)) });
        row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static TextBlock Info(string text) => new()
    {
        Text = text,
        Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
    };

    private async Task ConfirmAsync(string titleKey, string messageKey, Action action)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.Get(titleKey),
            Content = Loc.Get(messageKey),
            PrimaryButtonText = Loc.Get("Common_Ok"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            action();
            Done();
        }
    }

    private void Done()
    {
        _status.Message = Loc.Get("Priv_Done");
        _status.IsOpen = true;
    }

    private static long Size(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

    private static (int Count, long Bytes) Folder(string folder, string pattern)
    {
        if (!Directory.Exists(folder))
        {
            return (0, 0);
        }

        var files = Directory.EnumerateFiles(folder, pattern).Select(f => new FileInfo(f)).ToArray();
        return (files.Length, files.Sum(f => f.Length));
    }

    internal static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : value.ToString("0.#", CultureInfo.CurrentCulture) + " " + units[unit];
    }
}
