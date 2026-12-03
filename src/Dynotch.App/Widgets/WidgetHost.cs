using Dynotch.Core.Localization;
using Dynotch.Core.Widgets;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Dynotch.App.Widgets;

/// <summary>
/// Renders a <see cref="WidgetLayout"/> into a grid of cards; every card is a carousel (FlipView + pager) of its
/// widgets. Only the selected page of each carousel is active, and only while the host itself is active.
/// </summary>
internal sealed class WidgetHost : IDisposable
{
    private sealed record CellView(FlipView Flip, IReadOnlyList<WidgetView> Views);

    private readonly Grid _container;
    private readonly WidgetFactory _factory;
    private readonly List<CellView> _cells = [];
    private bool _active;

    private readonly Func<string, Brush> _brush;

    public WidgetHost(Grid container, WidgetFactory factory, Func<string, Brush> brush)
    {
        _container = container;
        _factory = factory;
        _brush = brush;
    }

    /// <summary>Builds the whole layout, or only one cell (the home card).</summary>
    public void Build(WidgetLayout layout, int? onlyCell = null)
    {
        Clear();
        var cells = onlyCell is { } index
            ? layout.Cells.Skip(index).Take(1).Select(c => c with { Span = 1 }).ToArray()
            : layout.Cells.ToArray();
        var columns = onlyCell is null ? layout.Columns : 1;

        var visible = cells.Where(c => c.VisibleWidgets.Count > 0).ToArray();
        if (visible.Length == 0)
        {
            _container.Children.Add(new TextBlock
            {
                Text = Loc.Get("Widgets_Empty"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = _brush("IslandSecondaryText"),
            });
            return;
        }

        for (var c = 0; c < columns; c++)
        {
            _container.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        // Flow layout: cells fill rows left to right; a cell that does not fit starts a new row.
        int row = 0, col = 0;
        _container.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        foreach (var cell in visible)
        {
            var span = Math.Min(cell.Span, columns);
            if (col + span > columns)
            {
                row++;
                col = 0;
                _container.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            }

            var card = BuildCell(cell);
            Grid.SetRow(card, row);
            Grid.SetColumn(card, col);
            Grid.SetColumnSpan(card, span);
            _container.Children.Add(card);
            col += span;
        }

        UpdateActive();
    }

    private Border BuildCell(WidgetCell cell)
    {
        var views = cell.VisibleWidgets.Select(_factory.Create).ToList();
        var flip = new FlipView { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), UseTouchAnimationsForAllNavigation = true };
        foreach (var view in views)
        {
            flip.Items.Add(view.View);
        }

        var grid = new Grid { RowSpacing = 2 };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(flip);

        if (views.Count > 1)
        {
            var pager = new PipsPager
            {
                NumberOfPages = views.Count,
                MaxVisiblePips = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, -4, 0, -4),
            };
            pager.SelectedIndexChanged += (_, _) => flip.SelectedIndex = pager.SelectedPageIndex;
            flip.SelectionChanged += (_, _) =>
            {
                pager.SelectedPageIndex = Math.Max(0, flip.SelectedIndex);
                UpdateActive();
            };
            Grid.SetRow(pager, 1);
            grid.Children.Add(pager);
        }

        _cells.Add(new CellView(flip, views));
        return new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = _brush("IslandCardBrush"),
            Padding = new Thickness(6, 6, 6, 4),
            Child = grid,
        };
    }

    /// <summary>Host visibility (panel on screen and this view shown).</summary>
    public void SetActive(bool active)
    {
        _active = active;
        UpdateActive();
    }

    private void UpdateActive()
    {
        foreach (var cell in _cells)
        {
            var selected = Math.Max(0, cell.Flip.SelectedIndex);
            for (var i = 0; i < cell.Views.Count; i++)
            {
                cell.Views[i].SetActive(_active && i == selected);
            }
        }
    }

    private void Clear()
    {
        foreach (var view in _cells.SelectMany(c => c.Views))
        {
            view.Dispose();
        }

        _cells.Clear();
        _container.Children.Clear();
        _container.RowDefinitions.Clear();
        _container.ColumnDefinitions.Clear();
    }

    public void Dispose() => Clear();
}
