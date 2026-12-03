using Dynotch.Core.Localization;
using Microsoft.UI.Xaml.Markup;

namespace Dynotch.App.Localization;

/// <summary>XAML access to localized strings: <c>Text="{l:Loc Key=Tray_Exit}"</c>.</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class LocExtension : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    protected override object ProvideValue() => Loc.Get(Key);
}
