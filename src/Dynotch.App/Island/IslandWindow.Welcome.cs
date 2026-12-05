using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Island;

/// <summary>
/// First-run welcome (spec §57: no long wizard). After installing, the island shows a one-line hint; the first time
/// the panel opens it shows this single page with four tips and a "Get started" button, then the user explores.
/// It never comes back once closed.
/// </summary>
public sealed partial class IslandWindow
{
    private bool _welcomeBuilt;

    /// <summary>Called when the panel opens: the first time after installing, the welcome page comes first.</summary>
    private void ShowWelcomeIfPending()
    {
        if (_shown == IslandPresentation.Panel && _panelView == PanelPage.Home && _settings.Current.General.WelcomePending)
        {
            ShowPanelView(PanelPage.Welcome);
        }
    }

    private void BuildWelcomePage()
    {
        if (_welcomeBuilt)
        {
            return;
        }

        _welcomeBuilt = true;
        var primary = (Brush)Root.Resources["IslandPrimaryText"];
        var secondary = (Brush)Root.Resources["IslandSecondaryText"];
        var stack = new StackPanel { Spacing = 10, Padding = new Thickness(4, 2, 4, 4) };
        var title = new TextBlock { Text = Loc.Get("Welcome_Title"), FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = primary };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        stack.Children.Add(title);

        (string Glyph, string Text)[] tips =
        [
            ("", Loc.Get("Welcome_TipHover")),
            ("", Loc.Format("Welcome_TipShortcut", _settings.Current.Hotkeys.OpenIsland)),
            ("", Loc.Get("Welcome_TipButtons")),
            ("", Loc.Get("Welcome_TipTray")),
        ];
        foreach (var (glyph, text) in tips)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)Root.Resources["IconFont"], FontSize = 16, Foreground = primary, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) });
            var body = new TextBlock { Text = text, FontSize = 12.5, TextWrapping = TextWrapping.WrapWholeWords, Foreground = secondary };
            Grid.SetColumn(body, 1);
            row.Children.Add(body);
            stack.Children.Add(row);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        var settings = PillButton("", Loc.Get("Welcome_Settings"));
        settings.Click += (s, e) =>
        {
            FinishWelcome();
            OnSettingsClick(s, e);
        };
        var start = PillButton("", Loc.Get("Welcome_Start"));
        start.Click += (_, _) => FinishWelcome();
        buttons.Children.Add(settings);
        buttons.Children.Add(start);
        stack.Children.Add(buttons);
        PanelWelcome.Children.Add(stack);
    }

    private void FinishWelcome()
    {
        _settings.Update(s => s with { General = s.General with { WelcomePending = false } });
        ShowPanelView(PanelPage.Home);
    }
}
