using System.Globalization;
using Dynotch.Core.Localization;
using Dynotch.Core.Privacy;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Dynotch.App.Island;

/// <summary>
/// Privacy indicators (spec §16): dots in the compact capsule while an app uses the microphone (orange) or camera
/// (green); in the panel, a pill in place of the date that lists the apps when clicked.
/// </summary>
public sealed partial class IslandWindow
{
    private PrivacyModule? _privacy;

    private void InitializePrivacy(PrivacyModule privacy)
    {
        _privacy = privacy;
        privacy.Changed += (_, _) => _dispatcher.TryEnqueue(RefreshPrivacy);
        RefreshPrivacy();
    }

    private void RefreshPrivacy()
    {
        var active = _privacy?.Active ?? [];
        var mic = active.Any(u => u.Resource == PrivacyResource.Microphone);
        var cam = active.Any(u => u.Resource == PrivacyResource.Camera);
        var any = mic || cam;

        CompactPrivacy.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        PrivacyMicDot.Visibility = mic ? Visibility.Visible : Visibility.Collapsed;
        PrivacyCamDot.Visibility = cam ? Visibility.Visible : Visibility.Collapsed;

        PanelPrivacy.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        PanelDate.Visibility = any || _panelHeaderNarrow ? Visibility.Collapsed : Visibility.Visible;
        PanelPrivacyMic.Visibility = PrivacyMicDot.Visibility;
        PanelPrivacyCam.Visibility = PrivacyCamDot.Visibility;
        var apps = active.Select(u => u.AppName).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        PanelPrivacyText.Text = apps.Count switch
        {
            0 => string.Empty,
            1 => apps[0],
            _ => Loc.Format("Privacy_AppsCount", apps.Count),
        };
        var summary = string.Join(", ", active.Select(u => $"{u.AppName} ({ResourceName(u.Resource)})"));
        ToolTipService.SetToolTip(PanelPrivacy, any ? summary : null);
        AutomationProperties.SetName(PanelPrivacy, any ? $"{Loc.Get("Privacy_InUse")}: {summary}" : string.Empty);
        AutomationProperties.SetName(CompactPrivacy, any ? $"{Loc.Get("Privacy_InUse")}: {summary}" : string.Empty);
    }

    private static string ResourceName(PrivacyResource resource) =>
        Loc.Get(resource == PrivacyResource.Camera ? "Control_Camera" : "Control_Microphone");

    /// <summary>Who is using what, and since when.</summary>
    private void OnPrivacyClick(object sender, RoutedEventArgs e)
    {
        var active = _privacy?.Active ?? [];
        if (active.Count == 0)
        {
            return;
        }

        var list = new StackPanel { Spacing = 8, MinWidth = 220 };
        list.Children.Add(new TextBlock
        {
            Text = Loc.Get("Privacy_InUse"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        });
        foreach (var usage in active)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new Ellipse
            {
                Width = 8,
                Height = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = (Brush)(usage.Resource == PrivacyResource.Camera ? PanelPrivacyCam.Fill : PanelPrivacyMic.Fill),
            });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = usage.AppName, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            text.Children.Add(new TextBlock
            {
                Text = Loc.Format("Privacy_Since", ResourceName(usage.Resource),
                    usage.Since.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)),
                FontSize = 12,
                Opacity = 0.75,
            });
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            list.Children.Add(row);
        }

        var settings = new HyperlinkButton { Content = Loc.Get("Privacy_OpenSettings"), Padding = new Thickness(0) };
        settings.Click += (_, _) =>
        {
            _interaction.Collapse();
            var camera = active.All(u => u.Resource == PrivacyResource.Camera);
            _control?.Execute(camera ? Dynotch.Core.ControlCenter.SystemAction.OpenCameraSettings
                                     : Dynotch.Core.ControlCenter.SystemAction.OpenMicrophoneSettings);
        };
        list.Children.Add(settings);
        new Flyout { Content = list, Placement = FlyoutPlacementMode.Bottom }.ShowAt(PanelPrivacy);
    }
}
