using Dynotch.Core.Localization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Island;

/// <summary>The panel shows one view at a time: home (cards), clipboard history or file tray.</summary>
public sealed partial class IslandWindow
{
    private enum PanelPage { Home, Clipboard, Files, Widgets, Record, Timers, Control, Notes, Lyrics, Welcome }

    private PanelPage _panelView = PanelPage.Home;

    private void InitializePanelViews()
    {
        Root.IsTabStop = true;
        Root.KeyDown += OnRootKeyDown;
        SetButtonLabel(ClipboardButton, "Clip_Title");
        SetButtonLabel(FilesButton, "Shelf_Title");
    }

    private void OnRootKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape && _keyboardMode)
        {
            e.Handled = true;
            ExitKeyboardMode();
            _interaction.Collapse();
        }
    }

    private void OnClipboardViewClick(object sender, RoutedEventArgs e) =>
        ShowPanelView(_panelView == PanelPage.Clipboard ? PanelPage.Home : PanelPage.Clipboard);

    private void OnFilesViewClick(object sender, RoutedEventArgs e) =>
        ShowPanelView(_panelView == PanelPage.Files ? PanelPage.Home : PanelPage.Files);

    private void ShowPanelView(PanelPage view)
    {
        if (view != PanelPage.Notes && _panelView == PanelPage.Notes)
        {
            LeaveNotesPage();
        }

        _panelView = view;
        PanelBody.Visibility = view == PanelPage.Home ? Visibility.Visible : Visibility.Collapsed;
        PanelClipboard.Visibility = view == PanelPage.Clipboard ? Visibility.Visible : Visibility.Collapsed;
        PanelFiles.Visibility = view == PanelPage.Files ? Visibility.Visible : Visibility.Collapsed;
        PanelWidgets.Visibility = view == PanelPage.Widgets ? Visibility.Visible : Visibility.Collapsed;
        PanelRecord.Visibility = view == PanelPage.Record ? Visibility.Visible : Visibility.Collapsed;
        PanelTimers.Visibility = view == PanelPage.Timers ? Visibility.Visible : Visibility.Collapsed;
        PanelControlScroll.Visibility = view == PanelPage.Control ? Visibility.Visible : Visibility.Collapsed;
        PanelNotes.Visibility = view == PanelPage.Notes ? Visibility.Visible : Visibility.Collapsed;
        PanelLyrics.Visibility = view == PanelPage.Lyrics ? Visibility.Visible : Visibility.Collapsed;
        PanelWelcome.Visibility = view == PanelPage.Welcome ? Visibility.Visible : Visibility.Collapsed;

        // The active view's button is highlighted; clicking it again returns home.
        Highlight(ClipboardButton, view == PanelPage.Clipboard);
        Highlight(FilesButton, view == PanelPage.Files);
        Highlight(WidgetsButton, view == PanelPage.Widgets);
        Highlight(RecordButton, view == PanelPage.Record);
        Highlight(TimersButton, view == PanelPage.Timers);
        Highlight(ControlButton, view == PanelPage.Control);
        Highlight(NotesButton, view == PanelPage.Notes);

        // Secondary action of the view: clear (clipboard, tray) or customize (widgets).
        ClearViewButton.Visibility = view is PanelPage.Home or PanelPage.Record or PanelPage.Timers or PanelPage.Control or PanelPage.Notes or PanelPage.Lyrics or PanelPage.Welcome ? Visibility.Collapsed : Visibility.Visible;
        ClearViewButton.Content = view == PanelPage.Widgets ? "\uE70F" : "\uE74D";
        SetButtonLabel(ClearViewButton, view switch
        {
            PanelPage.Files => "Shelf_Clear",
            PanelPage.Widgets => "Widgets_Customize",
            _ => "Clip_ClearHistory",
        });

        switch (view)
        {
            case PanelPage.Clipboard:
                RefreshClipboardList();
                break;
            case PanelPage.Files:
                _files?.RemoveMissing();
                RefreshFilesList();
                break;
            case PanelPage.Record:
                RefreshRecordPage();
                break;
            case PanelPage.Timers:
                RefreshTimersPage();
                break;
            case PanelPage.Control:
                RefreshControlPage();
                break;
            case PanelPage.Notes:
                RefreshNotesPage();
                break;
            case PanelPage.Welcome:
                BuildWelcomePage();
                break;
        }

        UpdateTickTimer();

        if (view != PanelPage.Clipboard && !_interaction.IsHeld)
        {
            ExitKeyboardMode();
        }

        UpdateWidgetActivity();
    }

    /// <summary>
    /// Opens the panel on a given page in response to a global shortcut. The user just pressed keys for Dynotch,
    /// so the clipboard page can take keyboard focus right away (type to search).
    /// </summary>
    internal void OpenFromShortcut(Dynotch.Core.Hotkeys.HotkeyAction action)
    {
        _interaction.SetUserHidden(false);
        _interaction.OpenPanel();
        var page = action switch
        {
            Dynotch.Core.Hotkeys.HotkeyAction.Clipboard => PanelPage.Clipboard,
            Dynotch.Core.Hotkeys.HotkeyAction.Widgets => PanelPage.Widgets,
            Dynotch.Core.Hotkeys.HotkeyAction.Files => PanelPage.Files,
            Dynotch.Core.Hotkeys.HotkeyAction.Timer => PanelPage.Timers,
            _ => PanelPage.Home,
        };

        // Wait for the panel to be applied (presentation changes are dispatched).
        _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            ShowPanelView(page);
            // Opened from the keyboard: keep it open (focused) until Esc or a click elsewhere.
            EnterKeyboardMode(focusSearch: page == PanelPage.Clipboard);
        });
    }

    /// <summary>Opens the panel on a page by name ("Control", "Timers"…); unknown names open the home page.</summary>
    internal void OpenPanelPage(string name)
    {
        var page = Enum.TryParse<PanelPage>(name, ignoreCase: true, out var p) ? p : PanelPage.Home;
        _interaction.SetUserHidden(false);
        _interaction.OpenPanel();
        _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            ShowPanelView(page);
            EnterKeyboardMode(focusSearch: false); // stays open until Esc or a click elsewhere
        });
    }

    private void Highlight(Button button, bool active) =>
        button.Background = (Brush)Root.Resources[active ? "IslandAccentSoftBrush" : "IslandButtonBrush"];

    private void OnClearView(object sender, RoutedEventArgs e)
    {
        switch (_panelView)
        {
            case PanelPage.Clipboard:
                _clipboard?.Clear();
                break;
            case PanelPage.Files:
                _files?.Clear();
                break;
            case PanelPage.Widgets:
                _interaction.Collapse();
                App.Current.ShowSettings("Widgets");
                break;
        }
    }

    /// <summary>Called when the presentation leaves the panel: views reset to home and keyboard mode ends.</summary>
    private void OnPresentationLeftPanel()
    {
        if (_panelView != PanelPage.Home)
        {
            ShowPanelView(PanelPage.Home);
        }

        ExitKeyboardMode();
    }
}
