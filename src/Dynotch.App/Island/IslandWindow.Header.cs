using Dynotch.Core.Islands;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Dynotch.App.Island;

/// <summary>
/// Panel header buttons in the order and with the visibility chosen in Settings → Island. Hidden buttons move to a
/// "More" menu so every function stays reachable; Settings always stays last. Buttons grow back to 34 px when few
/// are shown.
/// </summary>
public sealed partial class IslandWindow
{
    /// <summary>Label key and glyph of each configurable button (also used by the settings page).</summary>
    internal static readonly IReadOnlyDictionary<string, (string LabelKey, string Glyph)> HeaderButtonInfo = new Dictionary<string, (string, string)>
    {
        [PanelButtons.Search] = ("Tray_ScreenSearch", ""),
        [PanelButtons.Record] = ("Rec_PanelTitle", ""),
        [PanelButtons.Notes] = ("Notes_PageTitle", ""),
        [PanelButtons.Timers] = ("Timer_Title", ""),
        [PanelButtons.Control] = ("Control_Title", ""),
        [PanelButtons.Widgets] = ("Widgets_Title", ""),
        [PanelButtons.Files] = ("Shelf_Title", ""),
        [PanelButtons.Clipboard] = ("Clip_Title", ""),
        [PanelButtons.Pause] = ("Tray_Pause", "\uE708"),
        [PanelButtons.Hide] = ("Island_HideIsland", ""),
    };

    private Dictionary<string, (Button Button, RoutedEventHandler Click)> _headerButtons = [];
    private List<string> _hiddenHeaderButtons = [];

    private void InitializeHeader()
    {
        _headerButtons = new()
        {
            [PanelButtons.Search] = (SearchButton, OnScreenSearchClick),
            [PanelButtons.Record] = (RecordButton, OnRecordViewClick),
            [PanelButtons.Notes] = (NotesButton, OnNotesViewClick),
            [PanelButtons.Timers] = (TimersButton, OnTimersViewClick),
            [PanelButtons.Control] = (ControlButton, OnControlViewClick),
            [PanelButtons.Widgets] = (WidgetsButton, OnWidgetsViewClick),
            [PanelButtons.Files] = (FilesButton, OnFilesViewClick),
            [PanelButtons.Clipboard] = (ClipboardButton, OnClipboardViewClick),
            [PanelButtons.Pause] = (PauseButton, OnPauseClick),
            [PanelButtons.Hide] = (HideButton, OnHideClick),
        };
        SetButtonLabel(MoreButton, "Header_More");
        ApplyHeaderLayout();
        _settings.Changed += (_, e) =>
        {
            if (e.Previous.Island.PanelButtons != e.Current.Island.PanelButtons)
            {
                _dispatcher.TryEnqueue(ApplyHeaderLayout);
            }
        };
    }

    private void ApplyHeaderLayout()
    {
        var layout = PanelButtons.Parse(_settings.Current.Island.PanelButtons);
        foreach (var (button, _) in _headerButtons.Values)
        {
            HeaderButtons.Children.Remove(button);
        }

        var index = HeaderButtons.Children.IndexOf(ClearViewButton) + 1;
        foreach (var item in layout)
        {
            var button = _headerButtons[item.Id].Button;
            button.Visibility = item.Visible ? Visibility.Visible : Visibility.Collapsed;
            HeaderButtons.Children.Insert(index++, button);
        }

        _hiddenHeaderButtons = layout.Where(b => !b.Visible).Select(b => b.Id).ToList();
        MoreButton.Visibility = _hiddenHeaderButtons.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Worst case on screen: the visible buttons, More, Settings and the page's clear/customize button.
        var shown = layout.Count(b => b.Visible) + (_hiddenHeaderButtons.Count > 0 ? 1 : 0) + 2;
        var size = shown <= 11 ? 34 : 32;
        HeaderButtons.Spacing = shown <= 11 ? 4 : 2;
        foreach (var button in HeaderButtons.Children.OfType<Button>())
        {
            button.Width = size;
            button.Height = size;
            button.CornerRadius = new CornerRadius(size / 2.0);
        }
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        foreach (var id in _hiddenHeaderButtons)
        {
            var (button, click) = _headerButtons[id];
            var name = AutomationProperties.GetName(button);
            var item = new MenuFlyoutItem
            {
                Text = string.IsNullOrEmpty(name) ? Dynotch.Core.Localization.Loc.Get(HeaderButtonInfo[id].LabelKey) : name,
                Icon = new FontIcon { Glyph = button.Content as string ?? HeaderButtonInfo[id].Glyph },
            };
            item.Click += (_, args) => click(button, args);
            menu.Items.Add(item);
        }

        menu.ShowAt(MoreButton);
    }
}
