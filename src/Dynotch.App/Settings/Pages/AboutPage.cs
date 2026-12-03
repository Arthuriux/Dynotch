using System.Reflection;
using Dynotch.Core.Localization;

namespace Dynotch.App.Settings.Pages;

public sealed class AboutPage : SettingsPageBase
{
    public AboutPage() : base("Section_About")
    {
        var version = typeof(AboutPage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? typeof(AboutPage).Assembly.GetName().Version?.ToString() ?? "?";
        var plus = version.IndexOf('+');
        Paragraph(Loc.Format("About_Version", plus > 0 ? version[..plus] : version));
        Paragraph(Loc.Get("About_Description"));
        Header("Section_Privacy");
        Paragraph(Loc.Get("About_Privacy"));
    }
}
