using System.Diagnostics;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Media;
using Dynotch.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

/// <summary>Developer/diagnostic tools, including test activities for the state & priority system.</summary>
public sealed class AdvancedPage : SettingsPageBase
{
    public AdvancedPage() : base("Section_Advanced")
    {
        var states = App.Services.GetRequiredService<IslandStateMachine>();
        var time = App.Services.GetRequiredService<TimeProvider>();
        var paths = App.Services.GetRequiredService<AppPaths>();

        Header("Advanced_Simulate");
        Paragraph(Loc.Get("Advanced_Simulate_Desc"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(ActionButton("Sim_Notification", () => states.Post(new IslandActivity
        {
            Id = "sim.notification",
            Kind = IslandActivityKind.Notification,
            Priority = IslandPriority.High,
            Duration = TimeSpan.FromSeconds(6),
            RequestsPeek = true,
            Title = Loc.Get("SimText_NotificationTitle"),
            Subtitle = Loc.Get("SimText_NotificationBody"),
        })));
        row.Children.Add(ActionButton("Sim_Timer", () => states.Post(new IslandActivity
        {
            Id = "sim.timer",
            Kind = IslandActivityKind.Timer,
            Priority = IslandPriority.Normal,
            Duration = TimeSpan.FromSeconds(60),
            RequestsPeek = true,
            Title = Loc.Get("SimText_Timer"),
            Payload = new CountdownPayload(time.GetUtcNow().AddSeconds(60)),
        })));
        row.Children.Add(ActionButton("Sim_Recording", () => states.Post(new IslandActivity
        {
            Id = "sim.recording",
            Kind = IslandActivityKind.Recording,
            Priority = IslandPriority.Critical,
            RequestsPeek = true,
            Title = Loc.Get("SimText_Recording"),
            Payload = new StopwatchPayload(time.GetUtcNow()),
        })));
        row.Children.Add(ActionButton("Sim_Clipboard", () => states.Post(new IslandActivity
        {
            Id = "sim.clipboard",
            Kind = IslandActivityKind.Clipboard,
            Priority = IslandPriority.Low,
            Duration = TimeSpan.FromSeconds(4),
            RequestsPeek = true,
            Title = Loc.Get("SimText_Clipboard"),
        })));
        row.Children.Add(ActionButton("Sim_Media", () => states.Post(new IslandActivity
        {
            Id = "sim.media",
            Kind = IslandActivityKind.Media,
            Priority = IslandPriority.Normal,
            Duration = TimeSpan.FromSeconds(30),
            RequestsPeek = true,
            Title = Loc.Get("SimText_MediaTitle"),
            Subtitle = Loc.Get("SimText_MediaArtist"),
            Payload = new MediaSnapshot("Dynotch", Loc.Get("SimText_MediaTitle"), Loc.Get("SimText_MediaArtist"), null,
                MediaPlaybackStatus.Playing, TimeSpan.Zero, TimeSpan.FromMinutes(3), time.GetUtcNow(), 1.0, null, null,
                MediaCapabilities.None, null),
        })));
        row.Children.Add(ActionButton("Sim_Tray", () =>
        {
            // A harmless temporary text file, so the tray can be tried without dragging.
            var path = Path.Combine(Path.GetTempPath(), "Dynotch-prueba.txt");
            File.WriteAllText(path, Loc.Get("App_Name"));
            App.Services.GetRequiredService<Dynotch.Core.FileTray.FileTrayModule>().AddPaths([path]);
        }));
        row.Children.Add(ActionButton("Sim_Clear", states.Clear));
        Add(new ScrollViewer { Content = row, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled });

        Header("Advanced_Diagnostics");
        var diag = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        diag.Children.Add(ActionButton("Advanced_OpenLogs", () => OpenFolder(paths.Logs)));
        diag.Children.Add(ActionButton("Advanced_OpenData", () => OpenFolder(paths.Root)));
        Add(diag);

        // Spec §49: sanitized diagnostics ZIP.
        Card("Diag_Export", ActionButton("Diag_Export", () => _ = ExportDiagnosticsAsync()), "Diag_Export_Desc");
        Add(_status);
    }

    private readonly InfoBar _status = new() { IsOpen = false, Severity = InfoBarSeverity.Success, IsClosable = true };

    private async Task ExportDiagnosticsAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"dynotch-diagnostico-{DateTime.Now:yyyyMMdd-HHmm}" };
            picker.FileTypeChoices.Add("ZIP", [".zip"]);
            var hwnd = XamlRoot?.ContentIslandEnvironment?.AppWindowId is { } id ? Microsoft.UI.Win32Interop.GetWindowFromWindowId(id) : 0;
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            var services = App.Services;
            await services.GetRequiredService<Dynotch.Infrastructure.DiagnosticsExporter>().ExportAsync(
                file.Path,
                Dynotch.App.Platform.SystemInfo.Build(services),
                Settings.Export());
            _status.Message = Loc.Get("Diag_Exported");
            _status.IsOpen = true;
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Export diagnostics");
        }
    }

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Open folder");
        }
    }
}
