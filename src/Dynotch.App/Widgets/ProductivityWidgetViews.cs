using Dynotch.App.Platform.QuickLaunch;
using Dynotch.Core.Localization;
using Dynotch.Core.Productivity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Widgets;

/// <summary>Today's tasks (spec §25): tick them off here; the rest opens the Tasks page.</summary>
public sealed class TasksWidgetView : WidgetView
{
    private readonly TasksModule _tasks;
    private readonly Action<TaskView> _open;
    private readonly TextBlock _header;
    private readonly StackPanel _list = new() { Spacing = 2 };

    public TasksWidgetView(WidgetContext context, TasksModule tasks, Action<TaskView> open) : base(context)
    {
        _tasks = tasks;
        _open = open;
        _header = Text(12, Primary, semibold: true);
        var stack = new StackPanel { Spacing = 6, Padding = new Thickness(12, 10, 12, 8) };
        var top = new Grid();
        top.Children.Add(_header);
        var more = new Button
        {
            Content = "",
            FontFamily = context.IconFont,
            FontSize = 11,
            Width = 24,
            Height = 24,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Foreground = Secondary,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        AutomationProperties.SetName(more, Loc.Get("Tasks_Open"));
        more.Click += (_, _) => _open(TaskView.Today);
        top.Children.Add(more);
        stack.Children.Add(top);
        stack.Children.Add(_list);
        Content.Children.Add(stack);
    }

    public override void Refresh()
    {
        var today = _tasks.View(TaskView.Today);
        _header.Text = today.Count == 0 ? Loc.Get("Tasks_View_Today") : $"{Loc.Get("Tasks_View_Today")} · {today.Count}";
        _list.Children.Clear();
        foreach (var task in today.Take(4))
        {
            var row = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(0),
                MinHeight = 0,
                BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            content.Children.Add(new TextBlock { Text = "", FontFamily = Context.IconFont, FontSize = 12, Foreground = Secondary, VerticalAlignment = VerticalAlignment.Center });
            var title = Text(11.5, Primary);
            title.Text = task.Title;
            title.MaxWidth = 160;
            content.Children.Add(title);
            row.Content = content;
            AutomationProperties.SetName(row, Loc.Format("Tasks_MarkDoneNamed", task.Title));
            var id = task.Id;
            row.Click += (_, _) => _tasks.SetCompleted(id, true);
            _list.Children.Add(row);
        }

        if (today.Count == 0)
        {
            var empty = Text(11.5, Secondary);
            empty.Text = Loc.Get("Tasks_Empty_Today");
            empty.TextWrapping = TextWrapping.Wrap;
            empty.MaxLines = 2;
            _list.Children.Add(empty);
        }
    }

    protected override void OnActivated() => _tasks.Changed += OnChanged;

    protected override void OnDeactivated() => _tasks.Changed -= OnChanged;

    private void OnChanged(object? sender, EventArgs e) => Context.Dispatcher.TryEnqueue(() =>
    {
        if (IsActive)
        {
            Refresh();
        }
    });
}

/// <summary>The pinned (or latest) note (spec §26); clicking opens it, or a new one when there is none.</summary>
public sealed class NotesWidgetView : WidgetView
{
    private readonly NotesModule _notes;
    private readonly Action<string?> _open;
    private readonly Func<NoteColor, Brush> _brush;
    private readonly Button _card;
    private readonly TextBlock _title;
    private readonly TextBlock _body;
    private string? _noteId;

    public NotesWidgetView(WidgetContext context, NotesModule notes, Action<string?> open, Func<NoteColor, Brush> brush) : base(context)
    {
        _notes = notes;
        _open = open;
        _brush = brush;
        _title = Text(12.5, Primary, semibold: true);
        _body = Text(11, Secondary);
        _body.TextWrapping = TextWrapping.Wrap;
        _body.MaxLines = 4;
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(_title);
        stack.Children.Add(_body);
        _card = new Button
        {
            Content = stack,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(4),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(0),
        };
        _card.Click += (_, _) => _open(_noteId);
        Content.Children.Add(_card);
    }

    public override void Refresh()
    {
        var note = _notes.Search().FirstOrDefault();
        _noteId = note?.Id;
        _card.Background = _brush(note?.Color ?? NoteColor.Default);
        _title.Text = note is null ? Loc.Get("Notes_Title") : string.IsNullOrWhiteSpace(note.Title) ? Loc.Get("Notes_Untitled") : note.Title;
        _body.Text = note is null ? Loc.Get("Notes_WidgetEmpty") : note.Preview;
        AutomationProperties.SetName(_card, note is null ? Loc.Get("Notes_New") : _title.Text);
    }

    protected override void OnActivated() => _notes.Changed += OnChanged;

    protected override void OnDeactivated() => _notes.Changed -= OnChanged;

    private void OnChanged(object? sender, EventArgs e) => Context.Dispatcher.TryEnqueue(() =>
    {
        if (IsActive)
        {
            Refresh();
        }
    });
}

/// <summary>Quick launch (spec §29): up to eight pinned items; more are set up in Settings.</summary>
public sealed class QuickLaunchWidgetView : WidgetView
{
    private readonly QuickLaunchModule _launch;
    private readonly Action _configure;
    private readonly Action _launched;
    private readonly Grid _grid = new() { ColumnSpacing = 4, RowSpacing = 4, Padding = new Thickness(8) };

    public QuickLaunchWidgetView(WidgetContext context, QuickLaunchModule launch, Action configure, Action launched) : base(context)
    {
        _launch = launch;
        _configure = configure;
        _launched = launched;
        for (var i = 0; i < 4; i++)
        {
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Content.Children.Add(_grid);
    }

    public override void Refresh()
    {
        _grid.Children.Clear();
        var items = _launch.Items;
        if (items.Count == 0)
        {
            var add = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            };
            var stack = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock { Text = "", FontFamily = Context.IconFont, FontSize = 20, Foreground = Secondary, HorizontalAlignment = HorizontalAlignment.Center });
            var text = Text(11, Secondary);
            text.Text = Loc.Get("Launch_WidgetEmpty");
            text.TextWrapping = TextWrapping.Wrap;
            text.MaxLines = 2;
            text.TextAlignment = TextAlignment.Center;
            stack.Children.Add(text);
            add.Content = stack;
            add.Click += (_, _) => _configure();
            Grid.SetColumnSpan(add, 4);
            Grid.SetRowSpan(add, 2);
            _grid.Children.Add(add);
            return;
        }

        for (var i = 0; i < Math.Min(8, items.Count); i++)
        {
            var tile = Tile(items[i]);
            Grid.SetColumn(tile, i % 4);
            Grid.SetRow(tile, i / 4);
            _grid.Children.Add(tile);
        }
    }

    private Button Tile(QuickLaunchItem item)
    {
        var glyph = new TextBlock { Text = QuickLaunchIcons.GlyphFor(item.Kind), FontFamily = Context.IconFont, FontSize = 18, Foreground = Primary, HorizontalAlignment = HorizontalAlignment.Center };
        var image = new Image { Width = 22, Height = 22, Visibility = Visibility.Collapsed };
        var icon = new Grid { Height = 24 };
        icon.Children.Add(glyph);
        icon.Children.Add(image);
        var name = Text(9, Secondary);
        name.Text = item.Name;
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.MaxWidth = 44;
        var stack = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(icon);
        stack.Children.Add(name);
        var tile = new Button
        {
            Content = stack,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(2),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        AutomationProperties.SetName(tile, item.Name);
        ToolTipService.SetToolTip(tile, item.Name);
        var id = item.Id;
        tile.Click += (_, _) =>
        {
            if (_launch.Launch(id))
            {
                _launched(); // the panel steps aside for what was opened
            }
        };
        _ = LoadIconAsync(item, glyph, image);
        return tile;
    }

    private static async Task LoadIconAsync(QuickLaunchItem item, TextBlock glyph, Image image)
    {
        if (await QuickLaunchIcons.LoadAsync(item) is { } source)
        {
            image.Source = source;
            image.Visibility = Visibility.Visible;
            glyph.Visibility = Visibility.Collapsed;
        }
    }

    protected override void OnActivated() => _launch.Changed += OnChanged;

    protected override void OnDeactivated() => _launch.Changed -= OnChanged;

    private void OnChanged(object? sender, EventArgs e) => Context.Dispatcher.TryEnqueue(() =>
    {
        if (IsActive)
        {
            Refresh();
        }
    });
}
