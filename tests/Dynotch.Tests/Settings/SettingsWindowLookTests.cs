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
