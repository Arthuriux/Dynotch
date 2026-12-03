using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Dynotch.Core.Displays;
using Dynotch.Core.Hotkeys;
using Dynotch.Core.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace Dynotch.App.Platform;

/// <summary>Plain-text system report for the diagnostics ZIP (sanitized before export).</summary>
internal static class SystemInfo
{
    public static string Build(IServiceProvider services)
    {
        var sb = new StringBuilder();
        var version = typeof(SystemInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        sb.AppendLine($"Dynotch {version}");
        sb.AppendLine($"Generated: {DateTimeOffset.Now:O}");
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})");
        sb.AppendLine($"UI culture: {System.Globalization.CultureInfo.CurrentUICulture.Name}");

        using (var process = Process.GetCurrentProcess())
        {
            sb.AppendLine($"Uptime: {DateTime.Now - process.StartTime:g}");
            sb.AppendLine($"Working set: {process.WorkingSet64 / (1024 * 1024)} MB");
        }

        sb.AppendLine();
        sb.AppendLine("Displays:");
        foreach (var d in services.GetRequiredService<IDisplayService>().GetDisplays())
        {
            sb.AppendLine($"  #{d.Index} {d.Bounds.Width}x{d.Bounds.Height} work {d.WorkArea.Width}x{d.WorkArea.Height} scale {d.Scale:0.##}{(d.IsPrimary ? " primary" : string.Empty)}");
        }

        sb.AppendLine();
        sb.AppendLine("Modules:");
        var host = services.GetRequiredService<ModuleHost>();
        foreach (var module in services.GetServices<IIslandModule>())
        {
            sb.AppendLine($"  {module.Id}: {host.GetStatus(module.Id)}");
        }

        sb.AppendLine();
        sb.AppendLine("Shortcuts:");
        var hotkeys = services.GetRequiredService<HotkeyService>();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            sb.AppendLine($"  {action}: {hotkeys.GetState(action)}");
        }

        return sb.ToString();
    }
}
