using System.Globalization;
using Dynotch.App.Platform;
using Dynotch.App.Platform.Clipboard;
using Dynotch.Core.Clipboard;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Dynotch.App.Island;

/// <summary>Clipboard history view of the panel.</summary>
public sealed partial class IslandWindow
{
    private const int MaxClipboardRows = 60;

    private ClipboardModule? _clipboard;
    private bool _keyboardMode;
    private ClipboardFilter _clipboardFilter = ClipboardFilter.All;

    private void InitializeClipboard(ClipboardModule module)
    {
        _clipboard = module;
        module.History.Changed += (_, _) => _dispatcher.TryEnqueue(() =>
        {
            if (_panelView == PanelPage.Clipboard)
            {
                RefreshClipboardList();
            }
        });

        foreach (var (filter, key) in new[]
                 {
                     (ClipboardFilter.All, "Clip_FilterAll"), (ClipboardFilter.Text, "Clip_FilterText"),
                     (ClipboardFilter.Links, "Clip_FilterLinks"), (ClipboardFilter.Images, "Clip_FilterImages"),
                     (ClipboardFilter.Files, "Clip_FilterFiles"),
                 })
        {
            var chip = new ToggleButton
            {
                Content = Loc.Get(key),
                Tag = filter,
                FontSize = 11,
                Padding = new Thickness(9, 3, 9, 4),
                MinHeight = 0,
                MinWidth = 0,
                CornerRadius = new CornerRadius(12),
                IsChecked = filter == ClipboardFilter.All,
            };
            chip.Click += (_, _) => SetClipboardFilter(filter);
            ClipboardFilters.Children.Add(chip);
        }


        ClipboardSearch.TextChanged += (_, _) => RefreshClipboardList();
        ClipboardSearch.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => EnterKeyboardMode()), true);
        ClipboardSearch.KeyDown += OnClipboardSearchKeyDown;
    }

    private static void SetButtonLabel(Button button, string key)
    {
        var text = Loc.Get(key);
        AutomationProperties.SetName(button, text);
        ToolTipService.SetToolTip(button, text);
    }

    // ------------------------------------------------------------------ keyboard (search)

    /// <summary>
    /// The island never takes focus (WS_EX_NOACTIVATE). To type in the search box it is activated temporarily and held
    /// open; it returns to non-activating mode when it loses focus or leaves the panel.
    /// </summary>
    private void EnterKeyboardMode(bool focusSearch = true)
    {
        if (!_keyboardMode)
        {
            _keyboardMode = true;
            SetNoActivate(false);
            _interaction.SetHeld(true);
            WindowActivation.BringToFront(Hwnd);
        }

        if (focusSearch)
        {
            ClipboardSearch.Focus(FocusState.Programmatic);
        }
        else
        {
            Root.Focus(FocusState.Programmatic); // receives Escape
        }
    }

    private void ExitKeyboardMode()
    {
        if (!_keyboardMode)
        {
            return;
        }

        _keyboardMode = false;
        SetNoActivate(true);
        _interaction.SetHeld(false);
    }

    private void SetNoActivate(bool noActivate)
    {
        var ex = (long)Native.GetWindowLongPtr(Hwnd, Native.GWL_EXSTYLE);
        ex = noActivate ? ex | Native.WS_EX_NOACTIVATE : ex & ~Native.WS_EX_NOACTIVATE;
        Native.SetWindowLongPtr(Hwnd, Native.GWL_EXSTYLE, (nint)ex);
    }

    private void OnClipboardSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                e.Handled = true;
                ExitKeyboardMode();
                _interaction.Collapse();
                break;
            case VirtualKey.Enter:
                e.Handled = true;
                if (_clipboard?.History.Query(_clipboardFilter, ClipboardSearch.Text).FirstOrDefault() is { } first)
                {
                    _ = _clipboard.CopyAsync(first.Id);
                    ExitKeyboardMode();
                    _interaction.Collapse();
                }

                break;
        }
    }

    // ------------------------------------------------------------------ list

    private void SetClipboardFilter(ClipboardFilter filter)
    {
        _clipboardFilter = filter;
        foreach (var chip in ClipboardFilters.Children.OfType<ToggleButton>())
        {
            chip.IsChecked = (ClipboardFilter)chip.Tag == filter;
        }

        RefreshClipboardList();
    }

    private void RefreshClipboardList()
    {
        ClipboardList.Children.Clear();
        if (_clipboard is null)
        {
            return;
        }

        var items = _clipboard.History.Query(_clipboardFilter, ClipboardSearch.Text);
        if (items.Count == 0)
        {
            ClipboardList.Children.Add(new TextBlock
            {
                Text = Loc.Get(_clipboard.History.Count == 0 ? "Clip_Empty" : "Clip_NoResults"),
                FontSize = 12,
                Margin = new Thickness(2, 8, 0, 0),
                Foreground = (Brush)Root.Resources["IslandSecondaryText"],
            });
            return;
        }

        foreach (var entry in items.Take(MaxClipboardRows))
        {
            ClipboardList.Children.Add(BuildClipboardRow(entry));
        }
    }

    private Grid BuildClipboardRow(ClipboardEntry entry)
    {
        var row = new Grid
        {
            ColumnSpacing = 8,
            Padding = new Thickness(4, 3, 0, 3),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            CanDrag = true,
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Thumbnail / kind glyph.
        var thumb = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(7),
            Background = (Brush)Root.Resources["IslandBadgeBrush"],
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (entry.Kind == ClipboardItemKind.Image && entry.ImagePath is { } image && File.Exists(image))
        {
            thumb.Child = new Image
            {
                Stretch = Stretch.UniformToFill,
                Source = new BitmapImage(new Uri(image)) { DecodePixelWidth = 60, DecodePixelType = DecodePixelType.Logical },
            };
        }
        else
        {
            thumb.Child = new TextBlock
            {
                Text = entry.Kind switch
                {
                    ClipboardItemKind.Link => "",
                    ClipboardItemKind.Files => "",
                    _ => "",
                },
                FontFamily = (FontFamily)Root.Resources["IconFont"],
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Root.Resources["IslandPrimaryText"],
            };
        }

        row.Children.Add(thumb);

        // Text: preview + time (and pin marker).
        var detail = new TextBlock
        {
            Text = (entry.IsPinned ? "\U0001F4CC " : string.Empty) + entry.CapturedAt.ToLocalTime().ToString("t", CultureInfo.CurrentCulture),
            FontSize = 10.5,
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = entry.Kind == ClipboardItemKind.Image ? ClipboardModule.Describe(entry) : entry.Preview(140),
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        });
        text.Children.Add(detail);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        // Actions.
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(ActionButton(entry.IsPinned ? "" : "", entry.IsPinned ? "Clip_Unpin" : "Clip_Pin",
            () => _clipboard?.SetPinned(entry.Id, !entry.IsPinned), entry.IsPinned ? 1 : 0.7));
        if (entry.Kind != ClipboardItemKind.Text)
        {
            actions.Children.Add(ActionButton("", "Clip_Open", () => _clipboard?.Open(entry.Id)));
        }

        actions.Children.Add(ActionButton("", "Clip_Delete", () => _clipboard?.Delete(entry.Id)));
        Grid.SetColumn(actions, 2);
        row.Children.Add(actions);

        // Tap = copy again (with a short confirmation).
        AutomationProperties.SetName(row, $"{Loc.Get("Clip_Copy")}: {entry.Preview(60)}");
        row.Tapped += async (_, e) =>
        {
            e.Handled = true; // not an island click
            if (_clipboard is not null && await _clipboard.CopyAsync(entry.Id))
            {
                detail.Text = Loc.Get("Clip_CopiedShort");
            }
        };
        row.PointerEntered += (_, _) => row.Background = (Brush)Root.Resources["IslandHoverBrush"];
        row.PointerExited += (_, _) => row.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        // Drag the item into any app (Explorer, Discord, Paint, browser…).
        row.DragStarting += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var package = await WindowsClipboardProvider.BuildPackageAsync(entry);
                if (package is null)
                {
                    args.Cancel = true;
                    return;
                }

                args.AllowedOperations = DataPackageOperation.Copy;
                CopyPackage(package, args.Data);
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Clipboard drag failed.");
                args.Cancel = true;
            }
            finally
            {
                deferral.Complete();
            }
        };

        return row;
    }

    /// <summary>Copies the formats of a prepared package into the drag's own data package.</summary>
    private static void CopyPackage(DataPackage source, DataPackage target)
    {
        var view = source.GetView();
        target.RequestedOperation = DataPackageOperation.Copy;
        foreach (var format in view.AvailableFormats)
        {
            target.SetDataProvider(format, async request =>
            {
                var deferral = request.GetDeferral();
                try
                {
                    request.SetData(await view.GetDataAsync(format));
                }
                finally
                {
                    deferral.Complete();
                }
            });
        }
    }

    private Button ActionButton(string glyph, string labelKey, Action onClick, double opacity = 0.7)
    {
        var button = new Button
        {
            Content = glyph,
            Style = (Style)Root.Resources["IslandSmallMediaButton"],
            Width = 26,
            Height = 26,
            FontSize = 11,
            Opacity = opacity,
        };
        SetButtonLabel(button, labelKey);
        button.Click += (_, _) => onClick();
        return button;
    }

}
