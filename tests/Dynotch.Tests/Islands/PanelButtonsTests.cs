using Dynotch.Core.Islands;
using Dynotch.Core.Settings;

namespace Dynotch.Tests.Islands;

public class PanelButtonsTests
{
    [Fact]
    public void Default_lists_every_button_visible_in_factory_order()
    {
        var buttons = PanelButtons.Parse(PanelButtons.Default);
        Assert.Equal(PanelButtons.All, buttons.Select(b => b.Id));
        Assert.All(buttons, b => Assert.True(b.Visible));
    }

    [Fact]
    public void Parse_keeps_order_and_hidden_drops_unknown_and_appends_missing()
    {
        var buttons = PanelButtons.Parse(" clipboard, !SEARCH ,bogus,clipboard,!pause");
        Assert.Equal("clipboard", buttons[0].Id);
        Assert.Equal(new PanelButton("search", false), buttons[1]);
        Assert.Equal(new PanelButton("pause", false), buttons[2]);
        Assert.Equal(PanelButtons.All.Count, buttons.Count);
        Assert.All(buttons.Skip(3), b => Assert.True(b.Visible));
        Assert.Equal("clipboard,!search,!pause,record,notes,timers,control,widgets,files,hide", PanelButtons.Format(buttons));
    }

    [Fact]
    public void Settings_normalize_the_layout()
    {
        var normalized = SettingsNormalizer.Normalize(new AppSettings { Island = new IslandSettings { PanelButtons = "" } });
        Assert.Equal(PanelButtons.Default, normalized.Island.PanelButtons);
        Assert.Equal(PanelButtons.Default, new AppSettings().Island.PanelButtons);
    }
}
