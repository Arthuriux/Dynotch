using System.Globalization;
using Dynotch.Core.Localization;
using Dynotch.Core.Productivity;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dynotch.App.Island;

/// <summary>
/// Tasks (spec §25) and notes (spec §26) page of the panel. Tasks: Today / Upcoming / Completed, quick add, a flyout
/// to edit priority, date and reminder. Notes: search, list (pinned first) and an editor with color, pin and delete;
/// edits save a moment after typing stops and when leaving the editor.
/// </summary>
public sealed partial class IslandWindow
{
    private enum NotesTab { Tasks, Notes }

    private static readonly TimeSpan NoteSaveDelay = TimeSpan.FromMilliseconds(600);

    private TasksModule? _tasks;
    private NotesModule? _notes;
    private QuickLaunchModule? _quickLaunch;
    private NotesTab _notesTab = NotesTab.Tasks;
    private TaskView _taskView = TaskView.Today;
    private string? _openNoteId;
    private Button _tabTasks = null!;
    private Button _tabNotes = null!;
    private StackPanel _taskFilters = null!;
    private readonly Dictionary<TaskView, Button> _taskFilterButtons = [];
    private TextBox _noteSearch = null!;
    private Button _addButton = null!;
    private ScrollViewer _notesScroll = null!;
    private StackPanel _notesList = null!;
    private Grid _noteEditor = null!;
    private TextBox _noteText = null!;
    private StackPanel _noteSwatches = null!;
    private Button _notePin = null!;
    private TextBlock _noteDate = null!;
    private TextBox? _quickAdd;
    private DispatcherQueueTimer? _noteSaveTimer;

    private void InitializeProductivity(TasksModule tasks, NotesModule notes, QuickLaunchModule quickLaunch)
    {
        _tasks = tasks;
        _notes = notes;
        _quickLaunch = quickLaunch;
        SetButtonLabel(NotesButton, "Notes_PageTitle");
        BuildNotesPage();
        tasks.Changed += (_, _) => _dispatcher.TryEnqueue(() =>
        {
            if (_panelView == PanelPage.Notes && _notesTab == NotesTab.Tasks && _quickAdd is null)
            {
                RefreshNotesPage();
            }
        });
        notes.Changed += (_, _) => _dispatcher.TryEnqueue(() =>
        {
            if (_panelView == PanelPage.Notes && _notesTab == NotesTab.Notes && _openNoteId is null)
            {
                RefreshNotesPage();
            }
        });
    }

    /// <summary>Tasks, notes and quick launch widgets (they open this page or the quick launch settings).</summary>
    private void RegisterProductivityWidgets(Dynotch.App.Widgets.WidgetFactory factory)
    {
        if (_tasks is null || _notes is null || _quickLaunch is null)
        {
            return;
        }

        var tasks = _tasks;
        var notes = _notes;
        var launch = _quickLaunch;
        factory.Register(Dynotch.Core.Widgets.WidgetTypes.Tasks, (_, context) => new Dynotch.App.Widgets.TasksWidgetView(context, tasks, OpenTasks));
        factory.Register(Dynotch.Core.Widgets.WidgetTypes.Notes, (_, context) => new Dynotch.App.Widgets.NotesWidgetView(context, notes, OpenNote, c => NoteBrush(c, strong: false)));
        factory.Register(Dynotch.Core.Widgets.WidgetTypes.QuickLaunch, (_, context) => new Dynotch.App.Widgets.QuickLaunchWidgetView(context, launch, () =>
        {
            _interaction.Collapse();
            App.Current.ShowSettings("QuickLaunch");
        }, () => _interaction.Collapse()));
    }

    private void OnNotesViewClick(object sender, RoutedEventArgs e) =>
        ShowPanelView(_panelView == PanelPage.Notes ? PanelPage.Home : PanelPage.Notes);

    /// <summary>Opens the page from a widget: a task view, or a note (null id = a new note).</summary>
    private void OpenTasks(TaskView view)
    {
        _notesTab = NotesTab.Tasks;
        _taskView = view;
        ShowPanelView(PanelPage.Notes);
    }

    private void OpenNote(string? id)
    {
        _notesTab = NotesTab.Notes;
        ShowPanelView(PanelPage.Notes);
        if (_notes is null)
        {
            return;
        }

        var note = id is null ? _notes.Create() : _notes.Find(id);
        if (note is not null)
        {
            ShowNoteEditor(note, focus: id is null);
        }
    }

    // ------------------------------------------------------------ building

    private void BuildNotesPage()
    {
        PanelNotes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PanelNotes.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Toolbar: Tasks | Notes · filters or search · add.
        var toolbar = new Grid { ColumnSpacing = 8 };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        _tabTasks = Pill(Loc.Get("Tasks_Title"), () => SwitchNotesTab(NotesTab.Tasks));
        _tabNotes = Pill(Loc.Get("Notes_Title"), () => SwitchNotesTab(NotesTab.Notes));
        tabs.Children.Add(_tabTasks);
        tabs.Children.Add(_tabNotes);
        toolbar.Children.Add(tabs);

        _taskFilters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var view in new[] { TaskView.Today, TaskView.Upcoming, TaskView.Completed })
        {
            var button = Pill(string.Empty, () =>
            {
                _taskView = view;
                RefreshNotesPage();
            });
            button.FontSize = 11.5;
            _taskFilterButtons[view] = button;
            _taskFilters.Children.Add(button);
        }

        // In a narrow panel the filters ran over the Tasks/Notes tabs: they now clip and scroll sideways instead.
        var filterScroller = new ScrollViewer
        {
            Content = _taskFilters,
            HorizontalAlignment = HorizontalAlignment.Right,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Grid.SetColumn(filterScroller, 1);
        toolbar.Children.Add(filterScroller);

        _noteSearch = new TextBox
        {
            PlaceholderText = Loc.Get("Notes_Search"),
            Height = 30,
            MinHeight = 30,
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 12,
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(_noteSearch, Loc.Get("Notes_Search"));
        TypeIn(_noteSearch);
        _noteSearch.TextChanged += (_, _) => RefreshNotesList();
        Grid.SetColumn(_noteSearch, 1);
        toolbar.Children.Add(_noteSearch);

        _addButton = new Button { Style = (Style)Root.Resources["IslandMediaButton"], Content = "" };
        _addButton.Click += (_, _) => AddInCurrentTab();
        Grid.SetColumn(_addButton, 2);
        toolbar.Children.Add(_addButton);
        PanelNotes.Children.Add(toolbar);

        _notesList = new StackPanel { Spacing = 4 };
        _notesScroll = new ScrollViewer
        {
            Content = _notesList,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Grid.SetRow(_notesScroll, 1);
        PanelNotes.Children.Add(_notesScroll);

        BuildNoteEditor();
    }

    private void BuildNoteEditor()
    {
        _noteEditor = new Grid { RowSpacing = 6, Visibility = Visibility.Collapsed };
        _noteEditor.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _noteEditor.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_noteEditor, 1);

        var bar = new Grid { ColumnSpacing = 6 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var back = SmallIcon("", "Notes_Back");
        back.Click += (_, _) => CloseNoteEditor();
        bar.Children.Add(back);

        _noteSwatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var color in Enum.GetValues<NoteColor>())
        {
            var swatch = new Button
            {
                Width = 18,
                Height = 18,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(9),
                Background = NoteBrush(color, strong: true),
                BorderBrush = (Brush)Root.Resources["IslandPrimaryText"],
                Tag = color,
            };
            AutomationProperties.SetName(swatch, Loc.Get($"Notes_Color_{color}"));
            ToolTipService.SetToolTip(swatch, Loc.Get($"Notes_Color_{color}"));
            swatch.Click += (_, _) =>
            {
                if (_openNoteId is { } id)
                {
                    _notes?.SetColor(id, color);
                    MarkSwatch(color);
                }
            };
            _noteSwatches.Children.Add(swatch);
        }

        Grid.SetColumn(_noteSwatches, 1);
        bar.Children.Add(_noteSwatches);

        _noteDate = new TextBlock
        {
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        };
        Grid.SetColumn(_noteDate, 2);
        bar.Children.Add(_noteDate);

        _notePin = SmallIcon("", "Notes_Pin");
        _notePin.Click += (_, _) =>
        {
            if (_openNoteId is { } id && _notes?.Find(id) is { } note)
            {
                _notes.SetPinned(id, !note.Pinned);
                MarkPin(!note.Pinned);
            }
        };
        Grid.SetColumn(_notePin, 3);
        bar.Children.Add(_notePin);

        var delete = SmallIcon("", "Notes_Delete");
        delete.Click += (_, _) =>
        {
            if (_openNoteId is { } id)
            {
                _noteSaveTimer?.Stop();
                _openNoteId = null;
                _notes?.Delete(id);
                CloseNoteEditor();
            }
        };
        Grid.SetColumn(delete, 4);
        bar.Children.Add(delete);
        _noteEditor.Children.Add(bar);

        _noteText = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            PlaceholderText = Loc.Get("Notes_Placeholder"),
            MaxLength = NotesModule.MaxLength,
        };
        ScrollViewer.SetVerticalScrollBarVisibility(_noteText, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(_noteText, Loc.Get("Notes_Title"));
        TypeIn(_noteText);
        _noteText.TextChanged += (_, _) =>
        {
            if (_openNoteId is null)
            {
                return;
            }

            _noteSaveTimer ??= CreateNoteSaveTimer();
            _noteSaveTimer.Stop();
            _noteSaveTimer.Start();
        };
        Grid.SetRow(_noteText, 1);
        _noteEditor.Children.Add(_noteText);
        PanelNotes.Children.Add(_noteEditor);
    }

    private DispatcherQueueTimer CreateNoteSaveTimer()
    {
        var timer = _dispatcher.CreateTimer();
        timer.Interval = NoteSaveDelay;
        timer.IsRepeating = false;
        timer.Tick += (_, _) => SaveOpenNote();
        return timer;
    }

    /// <summary>The island does not take focus on its own: typing needs keyboard mode first.</summary>
    private void TypeIn(TextBox box) =>
        box.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) =>
        {
            EnterKeyboardMode(focusSearch: false);
            box.Focus(FocusState.Pointer);
        }), true);

    private Button Pill(string text, Action click)
    {
        var button = new Button
        {
            Content = text,
            Height = 30,
            MinHeight = 0,
            Padding = new Thickness(12, 0, 12, 0),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(0),
            FontSize = 12,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
            Background = (Brush)Root.Resources["IslandCardBrush"],
        };
        button.Click += (_, _) => click();
        return button;
    }

    private Button SmallIcon(string glyph, string key)
    {
        var button = new Button { Style = (Style)Root.Resources["IslandSmallMediaButton"], Content = glyph };
        SetButton(button, key);
        return button;
    }

    private void SetPill(Button pill, bool active) =>
        pill.Background = (Brush)Root.Resources[active ? "IslandAccentSoftBrush" : "IslandCardBrush"];

    // ------------------------------------------------------------ state

    private void SwitchNotesTab(NotesTab tab)
    {
        if (_openNoteId is not null)
        {
            CloseNoteEditor(refresh: false);
        }

        _notesTab = tab;
        RefreshNotesPage();
    }

    private void RefreshNotesPage()
    {
        if (_tasks is null || _notes is null)
        {
            return;
        }

        var tasks = _notesTab == NotesTab.Tasks;
        SetPill(_tabTasks, tasks);
        SetPill(_tabNotes, !tasks);
        _taskFilters.Visibility = tasks ? Visibility.Visible : Visibility.Collapsed;
        _noteSearch.Visibility = tasks || _openNoteId is not null ? Visibility.Collapsed : Visibility.Visible;
        _addButton.Visibility = _openNoteId is null && (!tasks || _taskView != TaskView.Completed) ? Visibility.Visible : Visibility.Collapsed;
        SetButton(_addButton, tasks ? "Tasks_Add" : "Notes_New");
        _notesScroll.Visibility = _openNoteId is null ? Visibility.Visible : Visibility.Collapsed;
        _noteEditor.Visibility = _openNoteId is null ? Visibility.Collapsed : Visibility.Visible;

        if (tasks)
        {
            var today = _tasks.Today;
            var all = _tasks.All;
            foreach (var (view, button) in _taskFilterButtons)
            {
                var count = TasksModule.Filter(all, view, today).Count;
                var name = Loc.Get($"Tasks_View_{view}");
                button.Content = view == TaskView.Completed || count == 0 ? name : $"{name} · {count}";
                SetPill(button, view == _taskView);
            }

            RefreshTaskList();
        }
        else if (_openNoteId is null)
        {
            RefreshNotesList();
        }
    }

    private void AddInCurrentTab()
    {
        if (_notesTab == NotesTab.Notes)
        {
            OpenNote(null);
            return;
        }

        if (_quickAdd is not null)
        {
            _quickAdd.Focus(FocusState.Programmatic);
            return;
        }

        var box = new TextBox
        {
            PlaceholderText = Loc.Get("Tasks_NewPlaceholder"),
            FontSize = 13,
            MaxLength = 500,
        };
        AutomationProperties.SetName(box, Loc.Get("Tasks_Add"));
        TypeIn(box);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                if (!string.IsNullOrWhiteSpace(box.Text))
                {
                    var due = _taskView == TaskView.Upcoming ? _tasks!.Today.AddDays(1) : (DateOnly?)null;
                    _tasks!.Add(box.Text, due: due);
                    box.Text = string.Empty; // stays open for the next one
                    RefreshTaskList();
                }
            }
            else if (e.Key == Windows.System.VirtualKey.Escape)
            {
                e.Handled = true;
                _quickAdd = null;
                RefreshNotesPage();
            }
        };
        box.LostFocus += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(box.Text) && _quickAdd == box)
            {
                _quickAdd = null;
                _dispatcher.TryEnqueue(RefreshNotesPage);
            }
        };
        _quickAdd = box;
        if (_taskView == TaskView.Completed)
        {
            _taskView = TaskView.Today;
        }

        RefreshNotesPage();
        EnterKeyboardMode(focusSearch: false);
        box.Focus(FocusState.Programmatic);
    }

    // ------------------------------------------------------------ tasks

    private void RefreshTaskList()
    {
        _notesList.Children.Clear();
        if (_quickAdd is not null)
        {
            _notesList.Children.Add(_quickAdd);
        }

        var tasks = _tasks!.View(_taskView);
        foreach (var task in tasks)
        {
            _notesList.Children.Add(TaskRow(task));
        }

        if (tasks.Count == 0 && _quickAdd is null)
        {
            _notesList.Children.Add(EmptyText(Loc.Get($"Tasks_Empty_{_taskView}")));
        }

        if (_taskView == TaskView.Completed && tasks.Count > 0)
        {
            var clear = new HyperlinkButton { Content = Loc.Get("Tasks_ClearCompleted"), FontSize = 12, Padding = new Thickness(4, 2, 4, 2) };
            clear.Click += (_, _) => _tasks.ClearCompleted();
            _notesList.Children.Add(clear);
        }
    }

    private TextBlock EmptyText(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Margin = new Thickness(4, 12, 4, 0),
        HorizontalAlignment = HorizontalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Foreground = (Brush)Root.Resources["IslandSecondaryText"],
    };

    private FrameworkElement TaskRow(TaskItem task)
    {
        var row = new Grid { ColumnSpacing = 8, MinHeight = 34, Padding = new Thickness(4, 2, 4, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var check = SmallIcon(task.Completed ? "" : "", task.Completed ? "Tasks_MarkOpen" : "Tasks_MarkDone");
        check.Click += (_, _) => _tasks?.SetCompleted(task.Id, !task.Completed);
        row.Children.Add(check);

        var title = new TextBlock
        {
            Text = task.Title,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)Root.Resources[task.Completed ? "IslandSecondaryText" : "IslandPrimaryText"],
            TextDecorations = task.Completed ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None,
        };
        ToolTipService.SetToolTip(title, task.Title);
        Grid.SetColumn(title, 1);
        row.Children.Add(title);

        var meta = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (task.Priority != TaskPriority.None && !task.Completed)
        {
            var priority = MetaIcon("", PriorityBrush(task.Priority));
            ToolTipService.SetToolTip(priority, Loc.Get($"Tasks_Priority_{task.Priority}"));
            meta.Children.Add(priority);
        }

        if (task.HasPendingReminder)
        {
            var bell = MetaIcon("", (Brush)Root.Resources["IslandSecondaryText"]);
            ToolTipService.SetToolTip(bell, task.RemindAt!.Value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
            meta.Children.Add(bell);
        }

        if (DueText(task) is { } due)
        {
            var overdue = !task.Completed && task.Due < _tasks!.Today;
            meta.Children.Add(new TextBlock
            {
                Text = due,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = overdue ? new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0x6B, 0x6B)) : (Brush)Root.Resources["IslandSecondaryText"],
            });
        }

        Grid.SetColumn(meta, 2);
        row.Children.Add(meta);

        var edit = SmallIcon("", "Tasks_Edit");
        edit.Click += (_, _) => ShowTaskEditor(task, edit);
        Grid.SetColumn(edit, 3);
        row.Children.Add(edit);

        return new Border { Child = row, CornerRadius = new CornerRadius(10), Background = (Brush)Root.Resources["IslandCardBrush"] };
    }

    private TextBlock MetaIcon(string glyph, Brush brush) => new()
    {
        Text = glyph,
        FontFamily = (FontFamily)Root.Resources["IconFont"],
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = brush,
    };

    private Brush PriorityBrush(TaskPriority priority) => priority switch
    {
        TaskPriority.High => new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0x45, 0x3A)),
        TaskPriority.Medium => new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0x9F, 0x0A)),
        _ => new SolidColorBrush(Color.FromArgb(0xFF, 0x0A, 0x84, 0xFF)),
    };

    private string? DueText(TaskItem task)
    {
        if (task.Due is not { } due)
        {
            return null;
        }

        var today = _tasks!.Today;
        return due == today ? Loc.Get("Tasks_Due_Today")
            : due == today.AddDays(1) ? Loc.Get("Tasks_Due_Tomorrow")
            : due == today.AddDays(-1) ? Loc.Get("Tasks_Due_Yesterday")
            : due.ToString(due.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.CurrentCulture);
    }

    /// <summary>Title, priority, date and reminder; save or delete.</summary>
    private void ShowTaskEditor(TaskItem task, FrameworkElement anchor)
    {
        EnterKeyboardMode(focusSearch: false);
        var panel = new StackPanel { Spacing = 10, Width = 280 };

        var title = new TextBox { Header = Loc.Get("Tasks_Field_Title"), Text = task.Title, MaxLength = 500 };
        panel.Children.Add(title);

        var priority = new ComboBox { Header = Loc.Get("Tasks_Field_Priority"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var p in Enum.GetValues<TaskPriority>())
        {
            priority.Items.Add(new ComboBoxItem { Content = Loc.Get($"Tasks_Priority_{p}"), Tag = p });
        }

        priority.SelectedIndex = (int)task.Priority;
        panel.Children.Add(priority);

        var due = new CalendarDatePicker
        {
            Header = Loc.Get("Tasks_Field_Due"),
            PlaceholderText = Loc.Get("Tasks_NoDate"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Date = task.Due is { } d ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue)) : null,
        };
        var clearDue = new HyperlinkButton { Content = Loc.Get("Tasks_ClearDate"), Padding = new Thickness(0), FontSize = 12 };
        clearDue.Click += (_, _) => due.Date = null;
        panel.Children.Add(due);
        panel.Children.Add(clearDue);

        var remind = new CheckBox { Content = Loc.Get("Tasks_Field_Reminder"), IsChecked = task.RemindAt is not null };
        var local = task.RemindAt?.ToLocalTime();
        var remindDate = new CalendarDatePicker
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Date = local is { } l ? new DateTimeOffset(l.Date) : due.Date ?? new DateTimeOffset(DateTime.Today),
        };
        var remindTime = new TimePicker
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinuteIncrement = 5,
            Time = local?.TimeOfDay ?? new TimeSpan(DateTime.Now.Hour + 1 >= 24 ? 23 : DateTime.Now.Hour + 1, 0, 0),
        };
        void SyncRemind() => remindDate.IsEnabled = remindTime.IsEnabled = remind.IsChecked == true;
        remind.Checked += (_, _) => SyncRemind();
        remind.Unchecked += (_, _) => SyncRemind();
        SyncRemind();
        panel.Children.Add(remind);
        panel.Children.Add(remindDate);
        panel.Children.Add(remindTime);

        var buttons = new Grid { ColumnSpacing = 8 };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var save = new Button { Content = Loc.Get("Tasks_Save"), HorizontalAlignment = HorizontalAlignment.Stretch, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var delete = new Button { Content = Loc.Get("Tasks_Delete"), HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetColumn(delete, 1);
        buttons.Children.Add(save);
        buttons.Children.Add(delete);
        panel.Children.Add(buttons);

        var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.Left };
        save.Click += (_, _) =>
        {
            DateTimeOffset? remindAt = null;
            if (remind.IsChecked == true && remindDate.Date is { } rd)
            {
                remindAt = new DateTimeOffset(rd.Date + remindTime.Time, TimeZoneInfo.Local.GetUtcOffset(rd.Date + remindTime.Time));
            }

            if (!string.IsNullOrWhiteSpace(title.Text))
            {
                _tasks?.Update(task with
                {
                    Title = title.Text,
                    Priority = (priority.SelectedItem as ComboBoxItem)?.Tag is TaskPriority p ? p : TaskPriority.None,
                    Due = due.Date is { } dd ? DateOnly.FromDateTime(dd.Date) : null,
                    RemindAt = remindAt,
                });
            }

            flyout.Hide();
        };
        delete.Click += (_, _) =>
        {
            flyout.Hide();
            _tasks?.Delete(task.Id);
        };
        flyout.ShowAt(anchor);
    }

    // ------------------------------------------------------------ notes

    private void RefreshNotesList()
    {
        _notesList.Children.Clear();
        var notes = _notes!.Search(_noteSearch.Text);
        foreach (var note in notes)
        {
            _notesList.Children.Add(NoteRow(note));
        }

        if (notes.Count == 0)
        {
            _notesList.Children.Add(EmptyText(Loc.Get(string.IsNullOrWhiteSpace(_noteSearch.Text) ? "Notes_Empty" : "Notes_NoResults")));
        }
    }

    private FrameworkElement NoteRow(NoteItem note)
    {
        var grid = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 0, 10, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new Border { Background = NoteBrush(note.Color, strong: true), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 6, 0, 6) });

        var text = new StackPanel { Padding = new Thickness(0, 6, 0, 6) };
        text.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(note.Title) ? Loc.Get("Notes_Untitled") : note.Title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        });
        if (!string.IsNullOrEmpty(note.Preview))
        {
            text.Children.Add(new TextBlock
            {
                Text = note.Preview,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)Root.Resources["IslandSecondaryText"],
            });
        }

        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (note.Pinned)
        {
            right.Children.Add(MetaIcon("", (Brush)Root.Resources["IslandSecondaryText"]));
        }

        right.Children.Add(new TextBlock
        {
            Text = NoteDate(note.UpdatedAt),
            FontSize = 11,
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        });
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        var button = new Button
        {
            Content = grid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 0, 0, 0),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(0),
            Background = NoteBrush(note.Color, strong: false),
        };
        AutomationProperties.SetName(button, string.IsNullOrWhiteSpace(note.Title) ? Loc.Get("Notes_Untitled") : note.Title);
        button.Click += (_, _) => ShowNoteEditor(note, focus: false);
        return button;
    }

    private static string NoteDate(DateTimeOffset when)
    {
        var local = when.ToLocalTime();
        var today = DateTime.Today;
        return local.Date == today ? local.ToString("t", CultureInfo.CurrentCulture)
            : local.Year == today.Year ? local.ToString("d MMM", CultureInfo.CurrentCulture)
            : local.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
    }

    private void ShowNoteEditor(NoteItem note, bool focus)
    {
        _openNoteId = null; // no save while the text is being loaded
        _noteText.Text = note.Text;
        _openNoteId = note.Id;
        _noteDate.Text = Loc.Format("Notes_Edited", NoteDate(note.UpdatedAt));
        MarkSwatch(note.Color);
        MarkPin(note.Pinned);
        RefreshNotesPage();
        if (focus)
        {
            EnterKeyboardMode(focusSearch: false);
            _noteText.Focus(FocusState.Programmatic);
        }
    }

    private void SaveOpenNote()
    {
        _noteSaveTimer?.Stop();
        if (_openNoteId is { } id)
        {
            _notes?.SetText(id, _noteText.Text);
        }
    }

    private void CloseNoteEditor(bool refresh = true)
    {
        if (_openNoteId is { } id)
        {
            SaveOpenNote();
            _openNoteId = null;
            _notes?.DeleteIfEmpty(id);
        }

        if (refresh)
        {
            RefreshNotesPage();
        }
    }

    /// <summary>Leaving the page (or the panel) saves the note being edited.</summary>
    private void LeaveNotesPage()
    {
        if (_openNoteId is not null)
        {
            CloseNoteEditor(refresh: false);
        }

        _quickAdd = null;
    }

    private void MarkSwatch(NoteColor selected)
    {
        foreach (var child in _noteSwatches.Children.OfType<Button>())
        {
            child.BorderThickness = new Thickness(child.Tag is NoteColor c && c == selected ? 2 : 0);
        }
    }

    private void MarkPin(bool pinned)
    {
        _notePin.Content = pinned ? "" : "";
        SetButton(_notePin, pinned ? "Notes_Unpin" : "Notes_Pin");
    }

    /// <summary>Note colors: a translucent tint for cards, a solid one for swatches and the side bar.</summary>
    private Brush NoteBrush(NoteColor color, bool strong)
    {
        var rgb = color switch
        {
            NoteColor.Yellow => (0xFF, 0xD6, 0x0A),
            NoteColor.Green => (0x30, 0xD1, 0x58),
            NoteColor.Blue => (0x0A, 0x84, 0xFF),
            NoteColor.Pink => (0xFF, 0x37, 0x5F),
            NoteColor.Purple => (0xBF, 0x5A, 0xF2),
            _ => (0x8E, 0x8E, 0x93),
        };
        if (color == NoteColor.Default && !strong)
        {
            return (Brush)Root.Resources["IslandCardBrush"];
        }

        return new SolidColorBrush(Color.FromArgb(strong ? (byte)0xFF : (byte)0x33, (byte)rgb.Item1, (byte)rgb.Item2, (byte)rgb.Item3));
    }
}
