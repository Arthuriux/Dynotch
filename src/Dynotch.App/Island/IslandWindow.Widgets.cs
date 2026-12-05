using Dynotch.App.Widgets;
using Dynotch.Core.Islands;
using Dynotch.Core.Widgets;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Island;

/// <summary>Widgets in the panel: the full layout (Widgets view) and the first carousel on the home page.</summary>
public sealed partial class IslandWindow
{
    private WidgetLayoutService? _widgetLayouts;
    private Dynotch.Core.SystemMonitor.SystemMonitorService? _systemMonitor;
    private WidgetHost? _fullWidgets;
    private WidgetHost? _homeWidgets;

    private void InitializeWidgets(WidgetLayoutService layouts, Dynotch.Core.SystemMonitor.SystemMonitorService monitor)
    {
        _widgetLayouts = layouts;
        _systemMonitor = monitor;
        Brush Brush(string key) => (Brush)Root.Resources[key];
        var factory = new WidgetFactory(
            new WidgetContext(_time, _dispatcher, (FontFamily)Root.Resources["IconFont"], Brush),
            _systemMonitor!,
            () => _settings.Current.SystemMonitor);
        RegisterProductivityWidgets(factory);
        factory.Register(WidgetTypes.Lyrics, (_, context) => new LyricsWidgetView(context, CreateLyricsView(compact: true)));
        _fullWidgets = new WidgetHost(PanelWidgets, factory, Brush);
        _homeWidgets = new WidgetHost(HomeWidgets, factory, Brush);
        BuildWidgets();
        layouts.Changed += (_, _) => _dispatcher.TryEnqueue(BuildWidgets);
        // The System widget's rows depend on the monitor settings.
        _settings.Changed += (_, e) =>
        {
            if (e.Previous.SystemMonitor != e.Current.SystemMonitor)
            {
                _dispatcher.TryEnqueue(BuildWidgets);
            }
        };
        SetButtonLabel(WidgetsButton, "Widgets_Title");
    }

    private void BuildWidgets()
    {
        if (_widgetLayouts is null)
        {
            return;
        }

        var layout = _widgetLayouts.Current;
        _fullWidgets?.Build(layout);
        _homeWidgets?.Build(layout, onlyCell: 0);
        UpdateWidgetActivity();
    }

    private void OnWidgetsViewClick(object sender, RoutedEventArgs e) =>
        ShowPanelView(_panelView == PanelPage.Widgets ? PanelPage.Home : PanelPage.Widgets);

    /// <summary>Widgets only work while on screen (spec §48): panel shown and their view/card visible.</summary>
    private void UpdateWidgetActivity()
    {
        var panelShown = _shown == IslandPresentation.Panel;
        _fullWidgets?.SetActive(panelShown && _panelView == PanelPage.Widgets);
        _homeWidgets?.SetActive(panelShown && _panelView == PanelPage.Home && PanelWidgetsCard.Visibility == Visibility.Visible);
        UpdateLyricsActivity();
    }
}
