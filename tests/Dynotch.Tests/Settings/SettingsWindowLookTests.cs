using Dynotch.Core.Settings;

namespace Dynotch.Tests.Settings;

public class SettingsWindowLookTests
{
    [Fact]
    public void Defaults_keep_the_previous_look()
    {
        var look = new AppSettings().Appearance.SettingsWindow;
        Assert.Equal(SettingsWindowStyle.System, look.Style);
        Assert.Equal(SettingsWindowBackdrop.Mica, look.Backdrop);
        Assert.Equal(SettingsWindowNavigation.Left, look.Navigation);
        Assert.False(look.IslandAccent);
        Assert.False(look.Compact);
    }

    [Fact]
    public void Round_trips_and_old_files_without_it_still_load()
    {
        var settings = new AppSettings();
        settings = settings with
        {
            Appearance = settings.Appearance with
            {
                SettingsWindow = new SettingsWindowLook { Style = SettingsWindowStyle.Island, Backdrop = SettingsWindowBackdrop.Acrylic, Navigation = SettingsWindowNavigation.Top, IslandAccent = true, Compact = true },
            },
        };

        var json = SettingsSerializer.Serialize(settings);
        Assert.Contains("\"Island\"", json, StringComparison.Ordinal);
        var back = SettingsSerializer.Deserialize(json, out var valid);
        Assert.True(valid);
        Assert.Equal(settings.Appearance.SettingsWindow, back.Appearance.SettingsWindow);

        var old = SettingsSerializer.Deserialize("""{"schemaVersion":1,"appearance":{"themeId":"midnight"}}""", out _);
        Assert.Equal(new SettingsWindowLook(), old.Appearance.SettingsWindow);
    }
}

public class NotificationTextSizeTests
{
    [Fact]
    public void Default_is_large_and_takes_part_in_equality()
    {
        var a = new NotificationSettings();
        Assert.Equal(NotificationTextSize.Large, a.TextSize);
        var b = a with { TextSize = NotificationTextSize.ExtraLarge };
        Assert.NotEqual(a, b); // a change must reach the settings Changed event
        Assert.Equal(a, b with { TextSize = NotificationTextSize.Large });
    }
}

public class NotificationIconOptionTests
{
    [Fact]
    public void Defaults_follow_text_with_no_tile_and_changes_are_seen()
    {
        var a = new NotificationSettings();
        Assert.Equal(NotificationIconSize.MatchText, a.IconSize);
        Assert.Equal(NotificationIconBackground.None, a.IconBackground);
        Assert.NotEqual(a, a with { IconSize = NotificationIconSize.Large });
        Assert.NotEqual(a, a with { IconBackground = NotificationIconBackground.Accent });
    }
}

public class NotificationFitOptionTests
{
    [Fact]
    public void Defaults_fit_the_island_show_two_earlier_messages_and_the_buttons()
    {
        var a = new NotificationSettings();
        Assert.True(a.FitToMessage);
        Assert.Equal(2, a.EarlierMessages);
        Assert.True(a.ShowActions);
        Assert.NotEqual(a, a with { FitToMessage = false });
        Assert.NotEqual(a, a with { EarlierMessages = 0 });
        Assert.NotEqual(a, a with { ShowActions = false });
        Assert.Equal(a.GetHashCode(), (a with { EarlierMessages = 3 } with { EarlierMessages = 2 }).GetHashCode());
    }

    [Theory]
    [InlineData(-4, 0)]
    [InlineData(1, 1)]
    [InlineData(9, 3)]
    public void Earlier_messages_are_kept_between_none_and_three(int stored, int expected)
    {
        var settings = new AppSettings { Notifications = new NotificationSettings { EarlierMessages = stored } };
        Assert.Equal(expected, SettingsNormalizer.Normalize(settings).Notifications.EarlierMessages);
    }

    [Fact]
    public void Settings_saved_before_these_options_get_the_defaults()
    {
        var old = SettingsSerializer.Deserialize("""{"schemaVersion":1,"notifications":{"textSize":"Large"}}""", out _);
        Assert.True(old.Notifications.FitToMessage);
        Assert.Equal(2, old.Notifications.EarlierMessages);
        Assert.True(old.Notifications.ShowActions);
    }
}
