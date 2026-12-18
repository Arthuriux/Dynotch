using System.Globalization;
using Dynotch.Core.Islands;
using Dynotch.Core.Layout;
using Dynotch.Core.Localization;
using Dynotch.Core.Notifications;
using Dynotch.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Island;

/// <summary>Notification views of the island (expanded badge icon and panel list).</summary>
public sealed partial class IslandWindow
{
    private const int MaxNotificationRows = 3;

    private NotificationModule? _notifications;

    /// <summary>Size (before scaling) of the expanded island fitted to the current notification; null = the configured size.</summary>
    private DipSize? _expandedFit;

    private void InitializeNotifications(NotificationModule module)
    {
        _notifications = module;
        module.Center.Changed += (_, _) => _dispatcher.TryEnqueue(() =>
        {
            RefreshNotifications();
            LayoutPanelCards();
        });
    }

    /// <summary>Shows the sender's app icon in the expanded badge when the current activity is a notification.</summary>
    private async void RefreshExpandedBadge(IslandActivity? activity)
    {
        ImageSource? image;
        if (activity?.Payload is Dynotch.Core.Clipboard.ClipboardEntry { ImagePath: { } path } && File.Exists(path))
        {
            image = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(path)) { DecodePixelWidth = 52 }; // copied image preview
        }
        else
        {
            image = await ImageDecoder.DecodeAsync((activity?.Payload as NotificationGroup)?.AppIcon, 120);
        }

        if (!ReferenceEquals(_states.Current, activity))
        {
            return; // superseded while decoding
        }

        ExpandedBadgeImage.Source = image;
        ExpandedGlyph.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
        FitBadgeIcon(activity, image is not null);
    }

    /// <summary>
    /// A notification gets its own layout in the expanded island: a larger app icon, the app and time on a small
    /// line, the sender in large type, the earlier messages of the conversation and the latest one, with open and
    /// dismiss buttons on the right. Other activities keep the regular layout. Sizes follow Configuración →
    /// Notificaciones; with "Ajustar la isla al mensaje" the island is only as large as the message needs.
    /// </summary>
    private void ApplyNotificationLayout(IslandActivity? activity)
    {
        if (activity?.Payload is not NotificationGroup group || activity.Kind != IslandActivityKind.Notification)
        {
            ExpandedHeader.Visibility = Visibility.Collapsed;
            ExpandedEarlier.Visibility = Visibility.Collapsed;
            ExpandedEarlier.Children.Clear();
            ExpandedNotifActions.Visibility = Visibility.Collapsed;
            ExpandedBadge.Width = ExpandedBadge.Height = 40;
            ExpandedBadge.CornerRadius = new CornerRadius(20);
            FitBadgeIcon(activity, ExpandedBadgeImage.Source is not null);
            ExpandedTitle.FontSize = 14;
            ExpandedSubtitle.FontSize = 12;
            ExpandedSubtitle.MaxLines = 2;
            SetExpandedFit(null);
            FitExpandedTextToHeight();
            return;
        }

        var settings = _settings.Current;
        var options = settings.Notifications;
        var (title, body, header, badge) = options.TextSize switch
        {
            NotificationTextSize.Normal => (15.0, 13.0, 11.0, 44.0),
            NotificationTextSize.ExtraLarge => (19.5, 16.5, 12.5, 58.0),
            _ => (17.0, 14.5, 11.5, 52.0),
        };

        badge = options.IconSize switch
        {
            NotificationIconSize.Small => 40,
            NotificationIconSize.Medium => 52,
            NotificationIconSize.Large => 64,
            _ => badge,
        };
        ExpandedBadge.Width = ExpandedBadge.Height = badge;
        ExpandedBadge.CornerRadius = new CornerRadius(badge * 0.28); // app-icon squircle rather than a dot
        FitBadgeIcon(activity, ExpandedBadgeImage.Source is not null);
        ExpandedHeader.FontSize = header;
        ExpandedTitle.FontSize = title;
        ExpandedSubtitle.FontSize = body;

        var when = group.Time.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
        ExpandedHeader.Text = $"{group.AppName} · {when}";
        ExpandedHeader.Visibility = Visibility.Visible;
        var sender = string.IsNullOrWhiteSpace(group.Title) ? group.AppName : group.Title!;
        ExpandedTitle.Text = group.Count > 1 ? $"{sender} ({group.Count})" : sender;
        var preview = options.ShowPreview ? group.Latest.Body : null;
        ExpandedSubtitle.Text = string.IsNullOrWhiteSpace(preview)
            ? (options.ShowPreview ? group.AppName : Loc.Get("Notif_PreviewHidden"))
            : preview;

        // Earlier messages of the same conversation, one line each, oldest first (like the chat itself).
        ExpandedEarlier.Children.Clear();
        var earlier = options.ShowPreview
            ? group.Items.Take(group.Count - 1).Select(i => i.Body).Where(b => !string.IsNullOrWhiteSpace(b)).TakeLast(options.EarlierMessages).ToArray()
            : [];
        foreach (var text in earlier)
        {
            ExpandedEarlier.Children.Add(new TextBlock
            {
                Text = text!.Replace('\n', ' '),
                FontSize = body * 0.92,
                MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)Root.Resources["IslandSecondaryText"],
            });
        }

        ExpandedEarlier.Visibility = earlier.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Open / dismiss. The test notification has no app behind it: dismiss only.
        var real = activity.Id.StartsWith(NotificationModule.ActivityPrefix, StringComparison.Ordinal);
        ExpandedNotifActions.Visibility = options.ShowActions ? Visibility.Visible : Visibility.Collapsed;
        ExpandedNotifOpen.Visibility = real ? Visibility.Visible : Visibility.Collapsed;
        SetActionLabel(ExpandedNotifOpen, $"{Loc.Get("Notif_Open")}: {group.AppName}");
        SetActionLabel(ExpandedNotifDismiss, Loc.Get("Notif_Dismiss"));

        var island = settings.Island;
        var maxHeight = NotificationMaxHeight(island);
        if (!options.FitToMessage)
        {
            // Fixed size: as many message lines as fit under the header, sender and earlier messages (padding 12 + 12).
            var free = island.ExpandedHeight - 24 - (header * 1.4) - (title * 1.35) - (earlier.Length * body * 0.92 * 1.35);
            ExpandedSubtitle.MaxLines = Math.Clamp((int)(free / (body * 1.35)), 1, 4);
            SetExpandedFit(null);
            FitExpandedTextToHeight();
            return;
        }

        ExpandedSubtitle.MaxLines = 3;
        SetExpandedFit(MeasureNotification(island.ExpandedWidth, island.CompactHeight, maxHeight));
        FitExpandedTextToHeight();
    }

    /// <summary>
    /// A low expanded island (e.g. 60 DIP) cut the second line of "Copiado" and similar messages and the icon: the
    /// badge shrinks to the height, the message keeps as many lines as fit (at least one), then the app/time line and
    /// earlier messages step aside, and open/dismiss sit side by side instead of stacked.
    /// </summary>
    private void FitExpandedTextToHeight()
    {
        var inner = ExpandedSize().Height - ExpandedInner.Padding.Top - ExpandedInner.Padding.Bottom;
        if (inner <= 0)
        {
            return;
        }

        var badge = Math.Max(24, Math.Min(ExpandedBadge.Width, inner));
        if (badge < ExpandedBadge.Width)
        {
            ExpandedBadge.CornerRadius = new CornerRadius(ExpandedBadge.CornerRadius.TopLeft * badge / ExpandedBadge.Width);
            ExpandedBadge.Width = ExpandedBadge.Height = badge;
        }

        var title = ExpandedTitle.FontSize * 1.35;
        var line = ExpandedSubtitle.FontSize * 1.35;
        double Used() => title
            + (ExpandedHeader.Visibility == Visibility.Visible ? ExpandedHeader.FontSize * 1.4 : 0)
            + (ExpandedEarlier.Visibility == Visibility.Visible ? ExpandedEarlier.Children.Count * line * 0.92 : 0);
        if (Used() + line > inner)
        {
            ExpandedEarlier.Visibility = Visibility.Collapsed;
        }

        if (Used() + line > inner)
        {
            ExpandedHeader.Visibility = Visibility.Collapsed;
        }

        ExpandedSubtitle.MaxLines = Math.Clamp((int)((inner - Used()) / line), 1, Math.Max(1, ExpandedSubtitle.MaxLines));
        ExpandedNotifActions.Orientation = inner < 64 ? Orientation.Horizontal : Orientation.Vertical;
    }

    /// <summary>The expanded island's size before scaling: fitted to a notification, or as configured.</summary>
    private DipSize ExpandedSize()
    {
        var island = _settings.Current.Island;
        return _expandedFit ?? new DipSize(island.ExpandedWidth, island.ExpandedHeight);
    }

    /// <summary>
    /// Applies a new fitted size to the expanded view. When the island is already open (a second message arrives
    /// while it is shown) it animates to the new size.
    /// </summary>
    private void SetExpandedFit(DipSize? fit)
    {
        if (_expandedFit == fit)
        {
            return;
        }

        _expandedFit = fit;
        var island = _settings.Current.Island;
        var size = ExpandedSize();
        ExpandedInner.Width = size.Width;
        ExpandedInner.Height = size.Height;
        ExpandedView.Width = size.Width * island.Scale;
        ExpandedView.Height = size.Height * island.Scale;
        if (_shown == IslandPresentation.Expanded)
        {
            _dispatcher.TryEnqueue(() =>
            {
                if (_shown == IslandPresentation.Expanded)
                {
                    ApplyPresentation(IslandPresentation.Expanded, animate: true);
                }
            });
        }
    }

    private void OnExpandedNotificationOpen(object sender, RoutedEventArgs e)
    {
        if (_states.Current is { Payload: NotificationGroup group })
        {
            _notifications?.Open(group.Key);
        }
    }

    private void OnExpandedNotificationDismiss(object sender, RoutedEventArgs e)
    {
        if (_states.Current is not { Payload: NotificationGroup group } current)
        {
            return;
        }

        if (current.Id.StartsWith(NotificationModule.ActivityPrefix, StringComparison.Ordinal))
        {
            _ = _notifications?.DismissAsync(group.Key);
        }
        else
        {
            _states.Dismiss(current.Id); // the test notification
        }
    }

    private static void SetActionLabel(Button button, string label)
    {
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
    }

    /// <summary>A conversation may grow taller than a single message, up to the panel height (the window already has room for it).</summary>
    private static double NotificationMaxHeight(IslandSettings island) =>
        Math.Max(island.ExpandedHeight, Math.Min(island.PanelHeight, 200));

    /// <summary>Size (before scaling) the expanded island needs for the notification now in its controls.</summary>
    private DipSize MeasureNotification(double maxWidth, double minHeight, double maxHeight)
    {
        var padding = ExpandedInner.Padding;
        var horizontal = padding.Left + padding.Right;
        var vertical = padding.Top + padding.Bottom;
        // RefreshMedia shows this grid a moment later; it may still be hidden from the previous activity (a song),
        // and a hidden grid measures as nothing.
        ExpandedGeneric.Visibility = Visibility.Visible;
        ExpandedGeneric.Measure(new Windows.Foundation.Size(maxWidth - horizontal, double.PositiveInfinity));
        var content = ExpandedGeneric.DesiredSize;

        // Not narrower than about two thirds of the configured width: a very short message still looks like a card.
        var minWidth = Math.Min(maxWidth, Math.Max(240, maxWidth * 0.66));
        var width = Math.Clamp(Math.Ceiling(content.Width + horizontal), minWidth, maxWidth);
        var height = Math.Clamp(Math.Ceiling(content.Height + vertical), minHeight, maxHeight);
        return new DipSize(width, height);
    }

    /// <summary>
    /// A notification with the app's own icon shows the icon itself, filling the badge, without the gray circle behind
    /// it (app logos already have their own shape and padding). Without an icon, or for other activities, the gray
    /// badge with a glyph or a small image stays.
    /// </summary>
    private void FitBadgeIcon(IslandActivity? activity, bool hasImage)
    {
        var notification = activity?.Kind == IslandActivityKind.Notification && activity.Payload is NotificationGroup;
        var background = notification ? _settings.Current.Notifications.IconBackground : NotificationIconBackground.Gray;
        var bare = hasImage && background == NotificationIconBackground.None;
        ExpandedBadge.Background = bare
            ? new SolidColorBrush(Microsoft.UI.Colors.Transparent)
            : (Brush)Root.Resources[background == NotificationIconBackground.Accent ? "IslandAccentSoftBrush" : "IslandBadgeBrush"];
        // Alone, the icon fills the badge; on a tile it keeps a margin. Other activities keep the small image.
        ExpandedBadgeImage.Width = ExpandedBadgeImage.Height = Math.Round(ExpandedBadge.Width * (bare ? 1.0 : notification ? 0.72 : 0.65));
    }

    private void RefreshNotifications()
    {
        NotificationList.Children.Clear();
        var groups = _notifications?.Center.Groups ?? [];
        var preview = _settings.Current.Notifications.ShowPreview;

        foreach (var group in groups.Take(MaxNotificationRows))
        {
            NotificationList.Children.Add(BuildRow(group, preview));
        }

        if (groups.Count > MaxNotificationRows)
        {
            NotificationList.Children.Add(new TextBlock
            {
                Text = $"+{groups.Count - MaxNotificationRows}",
                FontSize = 11,
                Margin = new Thickness(36, 0, 0, 0),
                Foreground = (Brush)Root.Resources["IslandSecondaryText"],
            });
        }
    }

    private Grid BuildRow(NotificationGroup group, bool preview)
    {
        var row = new Grid { ColumnSpacing = 8, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Padding = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Icon: app logo, or its initial.
        var iconHost = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Background = (Brush)Root.Resources["IslandBadgeBrush"], VerticalAlignment = VerticalAlignment.Center };
        var initial = new TextBlock
        {
            Text = string.IsNullOrEmpty(group.AppName) ? "?" : group.AppName[..1].ToUpper(CultureInfo.CurrentCulture),
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        };
        var image = new Image { Width = 20, Height = 20, Stretch = Stretch.Uniform };
        iconHost.Child = new Grid { Children = { initial, image } };
        _ = SetIconAsync(image, initial, group.AppIcon);
        row.Children.Add(iconHost);

        // Text: sender (+count) and time, then the message.
        var sender = string.IsNullOrWhiteSpace(group.Title) ? group.AppName : group.Title!;
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = group.Count > 1 ? $"{sender} ({group.Count})" : sender,
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        });
        var time = new TextBlock
        {
            Text = group.Time.ToLocalTime().ToString("t", CultureInfo.CurrentCulture),
            FontSize = 10.5,
            Margin = new Thickness(6, 0, 0, 0),
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        };
        Grid.SetColumn(time, 1);
        header.Children.Add(time);

        var detail = preview ? group.Latest.Body : null;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(header);
        text.Children.Add(new TextBlock
        {
            Text = detail ?? group.AppName,
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        // Resting the pointer on the text shows the whole message (only when previews are allowed: otherwise the body
        // stays hidden on purpose).
        if (!string.IsNullOrWhiteSpace(detail))
        {
            var full = new StackPanel { Spacing = 4, MaxWidth = 380 };
            full.Children.Add(new TextBlock { Text = sender, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            full.Children.Add(new TextBlock { Text = detail.Trim(), TextWrapping = TextWrapping.Wrap, MaxLines = 20, TextTrimming = TextTrimming.CharacterEllipsis });
            var tip = new ToolTip { Content = full, Placement = Microsoft.UI.Xaml.Controls.Primitives.PlacementMode.Bottom };
            ToolTipService.SetToolTip(text, tip);
        }

        var dismiss = new Button
        {
            Content = "",
            Style = (Style)Root.Resources["IslandSmallMediaButton"],
            FontSize = 10,
            Width = 24,
            Height = 24,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var dismissLabel = Loc.Get("Notif_Dismiss");
        AutomationProperties.SetName(dismiss, dismissLabel);
        ToolTipService.SetToolTip(dismiss, dismissLabel);
        var key = group.Key;
        dismiss.Click += (_, _) => _ = _notifications?.DismissAsync(key);
        Grid.SetColumn(dismiss, 2);
        row.Children.Add(dismiss);

        // Tapping the row opens the sender app.
        AutomationProperties.SetName(row, $"{Loc.Get("Notif_Open")}: {group.AppName}");
        row.Tapped += (_, e) =>
        {
            e.Handled = true; // don't toggle the panel
            _notifications?.Open(key);
        };
        EnableSwipeToDismiss(row, key);

        // Keyboard (spec §47): Tab reaches the row; Enter opens the app, Delete dismisses.
        row.IsTabStop = true;
        row.UseSystemFocusVisuals = true;
        AutomationProperties.SetHelpText(row, Loc.Get("Notif_KeyboardHelp"));
        row.KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Windows.System.VirtualKey.Enter:
                case Windows.System.VirtualKey.Space:
                    e.Handled = true;
                    _notifications?.Open(key);
                    break;
                case Windows.System.VirtualKey.Delete:
                case Windows.System.VirtualKey.Back:
                    e.Handled = true;
                    _ = _notifications?.DismissAsync(key);
                    break;
            }
        };

        return row;
    }

    /// <summary>
    /// Spec §11 "deslizar para descartar": the row follows a horizontal drag (mouse, pen or touch); released past a
    /// third of its width, or flicked, it is dismissed like the × button. A short drag springs back. A drag does not
    /// raise Tapped, so it never opens the app by accident.
    /// </summary>
    private void EnableSwipeToDismiss(Grid row, string key)
    {
        var shift = new TranslateTransform();
        row.RenderTransform = shift;
        row.ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateInertia;
        row.ManipulationStarted += (_, e) => e.Handled = true;
        row.ManipulationDelta += (_, e) =>
        {
            e.Handled = true;
            shift.X += e.Delta.Translation.X;
            row.Opacity = Math.Max(0.2, 1 - (Math.Abs(shift.X) / Math.Max(1, row.ActualWidth)));
            if (e.IsInertial && Math.Abs(shift.X) > row.ActualWidth)
            {
                e.Complete();
            }
        };
        row.ManipulationCompleted += (_, e) =>
        {
            e.Handled = true;
            var width = Math.Max(1, row.ActualWidth);
            var flick = Math.Abs(e.Velocities.Linear.X) > 1.2; // px per ms
            if (Math.Abs(shift.X) > width / 3 || flick)
            {
                row.IsHitTestVisible = false;
                shift.X = Math.Sign(shift.X == 0 ? e.Velocities.Linear.X : shift.X) * width;
                row.Opacity = 0;
                _ = _notifications?.DismissAsync(key);
            }
            else
            {
                shift.X = 0;
                row.Opacity = 1;
            }
        };
    }

    private static async Task SetIconAsync(Image image, TextBlock fallback, byte[]? bytes)
    {
        var decoded = await ImageDecoder.DecodeAsync(bytes, 40);
        image.Source = decoded;
        fallback.Visibility = decoded is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnClearNotifications(object sender, RoutedEventArgs e) => _ = _notifications?.DismissAllAsync();

    private bool _panelHasMedia;

    /// <summary>Narrow panel with a player and notifications: which of the two has the row.</summary>
    private bool _panelShowNotifications;

    private void OnPanelSwapClick(object sender, RoutedEventArgs e)
    {
        _panelShowNotifications = !_panelShowNotifications;
        LayoutPanelCards();
    }

    /// <summary>
    /// Arranges the panel cards: the player (if any) goes left; notifications take the next free slot;
    /// the activity list and the widgets placeholder fill what is left. A narrow panel has no room for two cards
    /// beside the player: alone, the player takes the whole row; with notifications, one of them takes the row and a
    /// small button inside it (bell and count beside the song, a note beside "Clear all") switches to the other.
    /// </summary>
    private void LayoutPanelCards()
    {
        var hasMedia = _panelHasMedia;
        var notificationCount = _notifications?.Center.Count ?? 0;
        var hasNotifications = notificationCount > 0;
        ClearNotificationsButton.Visibility = hasNotifications ? Visibility.Visible : Visibility.Collapsed;

        FrameworkElement left;
        FrameworkElement? right;
        var swap = false;
        if (hasMedia && _panelBodyNarrow)
        {
            swap = hasNotifications;
            left = swap && _panelShowNotifications ? PanelNotificationsCard : PanelMediaCard;
            right = null;
        }
        else if (hasMedia)
        {
            left = PanelMediaCard;
            right = hasNotifications ? PanelNotificationsCard : PanelActivityCard;
        }
        else if (hasNotifications)
        {
            left = PanelNotificationsCard;
            right = PanelActivityCard;
        }
        else
        {
            left = PanelActivityCard;
            right = PanelWidgetsCard;
        }

        foreach (var card in new FrameworkElement[] { PanelMediaCard, PanelNotificationsCard, PanelActivityCard, PanelWidgetsCard })
        {
            var shown = card == left || card == right;
            card.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumn(card, card == right ? 1 : 0);
            Grid.SetColumnSpan(card, card == left && right is null ? 2 : 1);
        }

        // The switch lives in the card that has the row: bell and count beside the song, a note beside "Clear all".
        var toNotifications = swap && left == PanelMediaCard;
        PanelToNotifications.Visibility = toNotifications ? Visibility.Visible : Visibility.Collapsed;
        PanelToPlayer.Visibility = swap && left == PanelNotificationsCard ? Visibility.Visible : Visibility.Collapsed;
        if (swap)
        {
            PanelNotificationCount.Text = notificationCount.ToString(System.Globalization.CultureInfo.CurrentCulture);
            var toList = $"{Loc.Get("Notif_Title")} ({notificationCount})";
            AutomationProperties.SetName(PanelToNotifications, toList);
            ToolTipService.SetToolTip(PanelToNotifications, toList);
            AutomationProperties.SetName(PanelToPlayer, Loc.Get("Panel_ShowPlayer"));
            ToolTipService.SetToolTip(PanelToPlayer, Loc.Get("Panel_ShowPlayer"));
        }

        PanelBody.ColumnDefinitions[0].Width = new GridLength(hasMedia && !swap ? 1.45 : 1, GridUnitType.Star);
        UpdateWidgetActivity();
    }
}
