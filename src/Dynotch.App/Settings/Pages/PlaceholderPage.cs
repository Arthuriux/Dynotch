using Dynotch.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

/// <summary>Sections whose feature arrives in a later phase: says what it will contain and when.</summary>
public sealed class PlaceholderPage : SettingsPageBase
{
    public PlaceholderPage(string sectionKey) : base($"Section_{sectionKey}")
    {
        var description = Loc.Get($"Placeholder_{sectionKey}");
        var known = !description.StartsWith('[');
        Add(new InfoBar
        {
            IsOpen = true,
            IsClosable = false,
            Severity = InfoBarSeverity.Informational,
            Title = Loc.Get("Placeholder_Coming"),
            Message = known ? description : Loc.Get("Placeholder_Text"),
            Margin = new Thickness(0, 4, 0, 0),
        });
    }
}
