using Dynotch.Core.Localization;
using Dynotch.Core.Widgets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace Dynotch.App.Settings.Pages;

/// <summary>
/// Widget layout editor (spec §22): mode, columns, cells (width, add/remove) and widgets (drag to reorder or move
/// between cells, hide, duplicate, remove, configure). Every change is applied to the island immediately.
/// </summary>
public sealed class WidgetsPage : SettingsPageBase
{
    private const string DragFormat = "dynotch/widget-id";
    private readonly WidgetLayoutService _layouts;

    public WidgetsPage() : base("Section_Widgets")
    {
        _layouts = App.Services.GetRequiredService<WidgetLayoutService>();
        var layout = _layouts.Current;

        Header("Widgets_Layout");
        Card("Widgets_Mode", Combo(
            [(WidgetLayoutMode.Carousel, Loc.Get("Widgets_ModeCarousel")), (WidgetLayoutMode.Grid, Loc.Get("Widgets_ModeGrid"))],
            layout.Mode, mode => Edit(l => l.WithMode(mode))));

        if (layout.Mode == WidgetLayoutMode.Grid)
        {
            Card("Widgets_Columns", Combo(Enumerable.Range(1, WidgetLayout.MaxColumns).Select(c => (c, c.ToString(System.Globalization.CultureInfo.CurrentCulture))),
                layout.Columns, c => Edit(l => l.WithColumns(c))));
        }

        Paragraph(Loc.Get("Widgets_DragHint"));

        for (var i = 0; i < layout.Cells.Count; i++)
        {
            AddCellEditor(layout, i);
        }

        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
        if (layout.Mode == WidgetLayoutMode.Grid && layout.Cells.Count < WidgetLayout.MaxCells)
        {
            bottom.Children.Add(ActionButton("Widgets_AddCell", () => Edit(l => l.AddCell())));
        }

        bottom.Children.Add(ActionButton("Widgets_Reset", () => Edit(_ => WidgetLayout.Default)));
        Add(bottom);
    }

    /// <summary>Applies a layout change and rebuilds the page from the new state.</summary>
    private void Edit(Func<WidgetLayout, WidgetLayout> change)
    {
        try
        {
            _layouts.Update(change);
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Widget layout edit");
        }

        RequestReload();
    }

    private void AddCellEditor(WidgetLayout layout, int index)
    {
        var cell = layout.Cells[index];
        var title = layout.Mode == WidgetLayoutMode.Carousel ? Loc.Get("Widgets_ModeCarousel") : Loc.Format("Widgets_Cell", index + 1);
        var header = new Grid { Margin = new Thickness(1, 18, 0, 6), ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], VerticalAlignment = VerticalAlignment.Center });

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (layout.Mode == WidgetLayoutMode.Grid && layout.Columns > 1)
        {
            tools.Children.Add(new TextBlock { Text = Loc.Get("Widgets_CellWidth"), VerticalAlignment = VerticalAlignment.Center });
            var span = Combo(Enumerable.Range(1, layout.Columns).Select(c => (c, c.ToString(System.Globalization.CultureInfo.CurrentCulture))),
                cell.Span, s => Edit(l => l.WithCellSpan(cell.Id, s)));
            span.MinWidth = 70;
            tools.Children.Add(span);
        }

        tools.Children.Add(AddWidgetButton(cell.Id));
        if (layout.Cells.Count > 1)
        {
            tools.Children.Add(ActionButton("Widgets_RemoveCell", () => Edit(l => l.RemoveCell(cell.Id))));
        }

        Grid.SetColumn(tools, 1);
        header.Children.Add(tools);
        Add(header);
        Add(BuildWidgetList(cell));
    }

    private DropDownButton AddWidgetButton(string cellId)
    {
        var menu = new MenuFlyout();
        foreach (var descriptor in _layouts.Registry.All.OrderBy(d => Loc.Get(d.TitleKey)))
        {
            var item = new MenuFlyoutItem { Text = Loc.Get(descriptor.TitleKey), Icon = new FontIcon { Glyph = descriptor.Glyph } };
            item.Click += (_, _) => Edit(l => l.AddWidget(descriptor.TypeId, cellId));
            menu.Items.Add(item);
        }

        return new DropDownButton { Content = Loc.Get("Widgets_AddWidget"), Flyout = menu };
    }

    /// <summary>
    /// A ListView per cell. Reordering inside a list and moving between lists both go through the same drop
    /// handler, which calls <see cref="WidgetLayout.MoveWidget"/> with the drop position.
    /// </summary>
    private ListView BuildWidgetList(WidgetCell cell)
    {
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            CanDragItems = true,
            AllowDrop = true,
            MinHeight = 56,
            Padding = new Thickness(0, 4, 0, 4),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
        };

        foreach (var widget in cell.Widgets)
        {
            list.Items.Add(BuildWidgetRow(widget));
        }

        list.DragItemsStarting += (_, e) =>
        {
            if (e.Items.FirstOrDefault() is FrameworkElement { Tag: string id })
            {
                e.Data.SetData(DragFormat, id);
                e.Data.RequestedOperation = DataPackageOperation.Move;
            }
        };
        list.DragOver += (_, e) =>
        {
            if (e.DataView.Contains(DragFormat))
            {
                e.AcceptedOperation = DataPackageOperation.Move;
            }
        };
        list.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(DragFormat) || await e.DataView.GetDataAsync(DragFormat) is not string id)
            {
                return;
            }

            var index = DropIndex(list, e);
            Edit(l =>
            {
                // Dropping below its own current position within the same cell shifts the target by one.
                var current = l.Cells.FirstOrDefault(c => c.Id == cell.Id)?.Widgets.ToList().FindIndex(w => w.Id == id) ?? -1;
                return l.MoveWidget(id, cell.Id, current >= 0 && current < index ? index - 1 : index);
            });
        };

        return list;
    }

    /// <summary>Index where the item should be inserted, from the pointer position over the list's items.</summary>
    private static int DropIndex(ListView list, DragEventArgs e)
    {
        for (var i = 0; i < list.Items.Count; i++)
        {
            if (list.ContainerFromIndex(i) is FrameworkElement container)
            {
                var y = e.GetPosition(container).Y;
                if (y < container.ActualHeight / 2)
                {
                    return i;
                }
            }
        }

        return list.Items.Count;
    }

    private Grid BuildWidgetRow(WidgetInstance widget)
    {
        var descriptor = _layouts.Registry.Find(widget.TypeId);
        var row = new Grid { Tag = widget.Id, ColumnSpacing = 12, Padding = new Thickness(4, 6, 4, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new FontIcon { Glyph = "", FontSize = 14, Opacity = 0.5 }); // drag handle
        var name = new TextBlock
        {
            Text = (descriptor is null ? widget.TypeId : Loc.Get(descriptor.TitleKey)) + (widget.Hidden ? $" ({Loc.Get("Widgets_Hidden")})" : string.Empty),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = widget.Hidden ? 0.55 : 1,
        };
        Grid.SetColumn(name, 1);
        row.Children.Add(name);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        if (descriptor?.Configurable == true && widget.TypeId == WidgetTypes.WorldClock)
        {
            actions.Children.Add(IconButton("", "Widgets_Configure", () => _ = ConfigureWorldClockAsync(widget)));
        }

        actions.Children.Add(IconButton(widget.Hidden ? "" : "", widget.Hidden ? "Widgets_Show" : "Widgets_Hide",
            () => Edit(l => l.SetHidden(widget.Id, !widget.Hidden))));
        actions.Children.Add(IconButton("", "Widgets_Duplicate", () => Edit(l => l.DuplicateWidget(widget.Id))));
        actions.Children.Add(IconButton("", "Widgets_Remove", () => Edit(l => l.RemoveWidget(widget.Id))));
        Grid.SetColumn(actions, 2);
        row.Children.Add(actions);
        return row;
    }

    private static Button IconButton(string glyph, string labelKey, Action onClick)
    {
        var label = Loc.Get(labelKey);
        var b = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 14 }, Padding = new Thickness(8, 6, 8, 6) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, label);
        ToolTipService.SetToolTip(b, label);
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>Picks the world clock's cities from the system time zones.</summary>
    private async Task ConfigureWorldClockAsync(WidgetInstance widget)
    {
        var zones = WorldClock.ParseZones(widget.Get(WorldClock.ZonesSettingKey)).ToList();
        var available = WorldClock.AvailableZones();
        var list = new StackPanel { Spacing = 4 };
        var hint = new TextBlock { Text = Loc.Format("Widgets_ZonesMax", WorldClock.MaxZones), Opacity = 0.7, FontSize = 12 };

        void Render()
        {
            list.Children.Clear();
            foreach (var zone in zones.ToArray())
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = $"{WorldClock.CityName(zone)}  ·  {zone}", VerticalAlignment = VerticalAlignment.Center });
                var remove = IconButton("", "Widgets_Remove", () =>
                {
                    zones.Remove(zone);
                    Render();
                });
                Grid.SetColumn(remove, 1);
                row.Children.Add(remove);
                list.Children.Add(row);
            }
        }

        var search = new AutoSuggestBox { PlaceholderText = Loc.Get("Widgets_AddZone"), QueryIcon = new SymbolIcon(Symbol.Find) };
        search.TextChanged += (s, e) =>
        {
            if (e.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            {
                return;
            }

            var q = s.Text.Trim();
            s.ItemsSource = q.Length < 2
                ? null
                : available.Where(z => z.Id.Contains(q, StringComparison.OrdinalIgnoreCase) || z.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                    .Take(12)
                    .Select(z => $"{z.Id} — {z.DisplayName}")
                    .ToArray();
        };
        search.SuggestionChosen += (s, e) =>
        {
            var id = (e.SelectedItem as string)?.Split(" — ")[0];
            if (id is not null && zones.Count < WorldClock.MaxZones && !zones.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                zones.Add(id);
                Render();
            }

            s.Text = string.Empty;
        };

        Render();
        var content = new StackPanel { Spacing = 10, MinWidth = 380 };
        content.Children.Add(list);
        content.Children.Add(search);
        content.Children.Add(hint);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.Get("Widgets_Zones"),
            Content = content,
            PrimaryButtonText = Loc.Get("Common_Save"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            Edit(l => l.Configure(widget.Id, WorldClock.ZonesSettingKey, WorldClock.FormatZones(zones)));
        }
    }
}
