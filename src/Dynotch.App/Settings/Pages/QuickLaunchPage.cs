using System.Collections.ObjectModel;
using Dynotch.App.Platform.QuickLaunch;
using Dynotch.Core.Localization;
using Dynotch.Core.Productivity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;

namespace Dynotch.App.Settings.Pages;

/// <summary>
/// Quick launch (spec §29): pin apps, folders, files and URLs, give each a name, arguments and icon, and drag them
/// into order. The quick launch widget shows the first eight.
/// </summary>
public sealed class QuickLaunchPage : SettingsPageBase
{
    private readonly QuickLaunchModule _launch;
    private readonly ObservableCollection<FrameworkElement> _rows = [];
    private readonly ListView _list;
    private readonly TextBlock _empty;

    public QuickLaunchPage() : base("Section_QuickLaunch")
    {
        _launch = App.Services.GetRequiredService<QuickLaunchModule>();

        Paragraph(Loc.Get("Launch_Intro"));
        var add = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 8) };
        add.Children.Add(AddButton("Launch_AddApp", "", () => _ = PickFileAsync(QuickLaunchKind.App)));
        add.Children.Add(AddButton("Launch_AddFile", "", () => _ = PickFileAsync(QuickLaunchKind.File)));
        add.Children.Add(AddButton("Launch_AddFolder", "", () => _ = PickFolderAsync()));
        add.Children.Add(AddButton("Launch_AddUrl", "", () => _ = EditAsync(new QuickLaunchItem { Kind = QuickLaunchKind.Url }, isNew: true)));
        Add(add);

        _list = new ListView
        {
            ItemsSource = _rows,
            SelectionMode = ListViewSelectionMode.None,
            CanDragItems = true,
            CanReorderItems = true,
            AllowDrop = true,
        };
        AutomationProperties.SetName(_list, Loc.Get("Section_QuickLaunch"));
        _list.DragItemsCompleted += (_, _) => _launch.Reorder(_rows.Select(r => (string)r.Tag).ToList());
        Add(_list);

        _empty = new TextBlock
        {
            Text = Loc.Get("Launch_Empty"),
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            Margin = new Thickness(1, 8, 0, 0),
        };
        Add(_empty);
        Paragraph(Loc.Get("Launch_DragHint"));

        Rebuild();
        _launch.Changed += OnChanged;
        Unloaded += (_, _) => _launch.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Rebuild);

    private static Button AddButton(string key, string glyph, Action click)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14 });
        content.Children.Add(new TextBlock { Text = Loc.Get(key) });
        var button = new Button { Content = content };
        AutomationProperties.SetName(button, Loc.Get(key));
        button.Click += (_, _) => click();
        return button;
    }

    private void Rebuild()
    {
        var items = _launch.Items;

        // A drag already put the rows in this order: rebuilding would interrupt nothing, but keep it cheap.
        _rows.Clear();
        foreach (var item in items)
        {
            _rows.Add(Row(item));
        }

        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement Row(QuickLaunchItem item)
    {
        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(4, 6, 4, 6), Tag = item.Id };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new FontIcon
        {
            Glyph = "", // gripper: drag to reorder
            FontSize = 14,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });

        var glyph = new FontIcon { Glyph = QuickLaunchIcons.GlyphFor(item.Kind), FontSize = 20 };
        var image = new Image { Width = 24, Height = 24, Visibility = Visibility.Collapsed };
        var icon = new Grid { Width = 28, Height = 28 };
        icon.Children.Add(glyph);
        icon.Children.Add(image);
        Grid.SetColumn(icon, 1);
        grid.Children.Add(icon);
        _ = LoadIconAsync(item, glyph, image);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(item.Arguments) ? item.Target : $"{item.Target}  {item.Arguments}",
            TextTrimming = TextTrimming.CharacterEllipsis,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);

        var edit = new Button { Content = new FontIcon { Glyph = "", FontSize = 14 } };
        AutomationProperties.SetName(edit, Loc.Format("Launch_EditNamed", item.Name));
        ToolTipService.SetToolTip(edit, Loc.Get("Launch_Edit"));
        edit.Click += (_, _) => _ = EditAsync(item, isNew: false);
        Grid.SetColumn(edit, 3);
        grid.Children.Add(edit);

        var remove = new Button { Content = new FontIcon { Glyph = "", FontSize = 14 } };
        AutomationProperties.SetName(remove, Loc.Format("Launch_RemoveNamed", item.Name));
        ToolTipService.SetToolTip(remove, Loc.Get("Launch_Remove"));
        remove.Click += (_, _) => _launch.Remove(item.Id);
        Grid.SetColumn(remove, 4);
        grid.Children.Add(remove);
        return grid;
    }

    private static async Task LoadIconAsync(QuickLaunchItem item, FontIcon glyph, Image image)
    {
        if (await QuickLaunchIcons.LoadAsync(item) is { } source)
        {
            image.Source = source;
            image.Visibility = Visibility.Visible;
            glyph.Visibility = Visibility.Collapsed;
        }
    }

    private nint OwnerHwnd => XamlRoot?.ContentIslandEnvironment?.AppWindowId is { } id ? Microsoft.UI.Win32Interop.GetWindowFromWindowId(id) : 0;

    private async Task PickFileAsync(QuickLaunchKind kind)
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = kind == QuickLaunchKind.App ? PickerLocationId.ComputerFolder : PickerLocationId.DocumentsLibrary };
            if (kind == QuickLaunchKind.App)
            {
                picker.FileTypeFilter.Add(".exe");
                picker.FileTypeFilter.Add(".lnk");
            }
            else
            {
                picker.FileTypeFilter.Add("*");
            }

            WinRT.Interop.InitializeWithWindow.Initialize(picker, OwnerHwnd);
            if (await picker.PickSingleFileAsync() is { } file)
            {
                await EditAsync(new QuickLaunchItem { Kind = kind, Target = file.Path }, isNew: true);
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Quick launch file picker");
        }
    }

    private async Task PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, OwnerHwnd);
            if (await picker.PickSingleFolderAsync() is { } folder)
            {
                await EditAsync(new QuickLaunchItem { Kind = QuickLaunchKind.Folder, Target = folder.Path }, isNew: true);
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Quick launch folder picker");
        }
    }

    /// <summary>Name, target, arguments (apps) and icon. A new item is only added when saved.</summary>
    private async Task EditAsync(QuickLaunchItem item, bool isNew)
    {
        var panel = new StackPanel { Spacing = 12, MinWidth = 380 };
        var name = new TextBox
        {
            Header = Loc.Get("Launch_Name"),
            Text = item.Name,
            PlaceholderText = string.IsNullOrWhiteSpace(item.Target) ? string.Empty : QuickLaunchModule.DefaultName(item.Kind, item.Target),
            MaxLength = 60,
        };
        var target = new TextBox
        {
            Header = Loc.Get(item.Kind == QuickLaunchKind.Url ? "Launch_Url" : "Launch_Target"),
            Text = item.Target,
            PlaceholderText = item.Kind == QuickLaunchKind.Url ? "https://" : string.Empty,
        };
        var arguments = new TextBox
        {
            Header = Loc.Get("Launch_Arguments"),
            Text = item.Arguments,
            Visibility = item.Kind == QuickLaunchKind.App ? Visibility.Visible : Visibility.Collapsed,
        };
        string? iconPath = item.IconPath;
        var iconText = new TextBlock
        {
            Text = iconPath is null ? Loc.Get("Launch_IconDefault") : Path.GetFileName(iconPath),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 180,
        };
        var chooseIcon = new Button { Content = Loc.Get("Launch_IconChoose") };
        var clearIcon = new Button { Content = Loc.Get("Launch_IconClear") };
        chooseIcon.Click += async (_, _) =>
        {
            try
            {
                var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                foreach (var ext in new[] { ".png", ".ico", ".jpg", ".jpeg", ".bmp" })
                {
                    picker.FileTypeFilter.Add(ext);
                }

                WinRT.Interop.InitializeWithWindow.Initialize(picker, OwnerHwnd);
                if (await picker.PickSingleFileAsync() is { } file)
                {
                    iconPath = file.Path;
                    iconText.Text = file.Name;
                }
            }
            catch (Exception ex)
            {
                App.LogUnexpected(ex, "Quick launch icon picker");
            }
        };
        clearIcon.Click += (_, _) =>
        {
            iconPath = null;
            iconText.Text = Loc.Get("Launch_IconDefault");
        };
        var iconRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        iconRow.Children.Add(chooseIcon);
        iconRow.Children.Add(clearIcon);
        iconRow.Children.Add(iconText);
        var iconBlock = new StackPanel { Spacing = 4 };
        iconBlock.Children.Add(new TextBlock { Text = Loc.Get("Launch_Icon") });
        iconBlock.Children.Add(iconRow);

        var error = new TextBlock
        {
            Text = Loc.Get("Launch_Invalid"),
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };
        panel.Children.Add(name);
        panel.Children.Add(target);
        panel.Children.Add(arguments);
        panel.Children.Add(iconBlock);
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.Get(isNew ? "Launch_AddTitle" : "Launch_Edit"),
            Content = panel,
            PrimaryButtonText = Loc.Get(isNew ? "Launch_Add" : "Launch_Save"),
            CloseButtonText = Loc.Get("Launch_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var edited = item with
            {
                Name = name.Text,
                Target = target.Text,
                Arguments = arguments.Text,
                IconPath = iconPath,
            };
            var ok = isNew ? _launch.Add(edited) : _launch.Update(edited);
            if (!ok)
            {
                args.Cancel = true;
                error.Text = Loc.Get(isNew && _launch.Items.Count >= QuickLaunchModule.MaxItems ? "Launch_Full" : "Launch_Invalid");
                error.Visibility = Visibility.Visible;
            }
        };

        try
        {
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Quick launch dialog");
        }
    }
}
