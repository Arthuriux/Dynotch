using Dynotch.Core.Islands;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Islands;

public class IslandInteractionControllerTests
{
    private static (IslandInteractionController C, FakeTimeProvider T) Create(InteractionMode mode, int hoverMs = 300, int dwellMs = 500)
    {
        var t = new FakeTimeProvider();
        var c = new IslandInteractionController(new InteractionOptions
        {
            Mode = mode,
            HoverDelay = TimeSpan.FromMilliseconds(hoverMs),
            Dwell = TimeSpan.FromMilliseconds(dwellMs),
            PeekDuration = TimeSpan.FromSeconds(3),
        }, t);
        return (c, t);
    }

    [Fact]
    public void Hover_expands_immediately_and_collapses_after_dwell()
    {
        var (c, t) = Create(InteractionMode.Hover);
        Assert.Equal(IslandPresentation.Compact, c.Presentation);

        c.PointerEntered();
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);

        c.PointerExited();
        t.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
        t.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(IslandPresentation.Compact, c.Presentation);
    }

    [Fact]
    public void Preview_shows_a_presentation_while_settings_change_then_returns()
    {
        var (c, t) = Create(InteractionMode.Smart); // nothing to show: hidden
        Assert.Equal(IslandPresentation.Hidden, c.Presentation);

        c.Preview(IslandPresentation.Expanded, TimeSpan.FromSeconds(2));
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
        t.Advance(TimeSpan.FromSeconds(1.5));
        c.Preview(IslandPresentation.Expanded, TimeSpan.FromSeconds(2)); // the slider moved again: time restarts
        t.Advance(TimeSpan.FromSeconds(1.5));
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);

        c.Preview(IslandPresentation.Panel, TimeSpan.FromSeconds(2));
        Assert.Equal(IslandPresentation.Panel, c.Presentation);
        t.Advance(TimeSpan.FromSeconds(2.1));
        Assert.Equal(IslandPresentation.Hidden, c.Presentation);
        Assert.Null(c.Previewing);

        // Paused still previews; the user's "hide" wins; Escape ends it.
        c.SetPaused(true);
        c.Preview(IslandPresentation.Compact, TimeSpan.FromSeconds(2));
        Assert.Equal(IslandPresentation.Compact, c.Presentation);
        c.Collapse();
        Assert.Equal(IslandPresentation.Hidden, c.Presentation);
        c.SetUserHidden(true);
        c.Preview(IslandPresentation.Expanded, TimeSpan.FromSeconds(2));
        Assert.Equal(IslandPresentation.Hidden, c.Presentation);
    }

    [Fact]
    public void Reentering_during_dwell_keeps_it_open()
    {
        var (c, t) = Create(InteractionMode.Hover);
        c.PointerEntered();
        c.PointerExited();
        t.Advance(TimeSpan.FromMilliseconds(300));
        c.PointerEntered();
        t.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
    }

    [Fact]
    public void HoverDelay_waits_and_cancels_when_leaving_early()
    {
        var (c, t) = Create(InteractionMode.HoverDelay, hoverMs: 300);
        c.PointerEntered();
        t.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(IslandPresentation.Compact, c.Presentation);
        c.PointerExited();
        t.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(IslandPresentation.Compact, c.Presentation);

        c.PointerEntered();
        t.Advance(TimeSpan.FromMilliseconds(301));
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
    }

    [Fact]
    public void Click_mode_ignores_hover_and_cycles_on_click()
    {
        var (c, _) = Create(InteractionMode.Click);
        c.PointerEntered();
        Assert.Equal(IslandPresentation.Compact, c.Presentation);
        c.Clicked();
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
        c.Clicked();
        Assert.Equal(IslandPresentation.Panel, c.Presentation);
        c.Clicked();
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
    }

    [Fact]
    public void Click_in_hover_mode_opens_panel_and_leaving_collapses_everything()
    {
        var (c, t) = Create(InteractionMode.Hover);
        c.PointerEntered();
        c.Clicked();
        Assert.Equal(IslandPresentation.Panel, c.Presentation);
        c.PointerExited();
        t.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(IslandPresentation.Compact, c.Presentation);
    }

    [Fact]
    public void Smart_mode_hides_without_activity()
    {
        var (c, _) = Create(InteractionMode.Smart);
        Assert.Equal(IslandPresentation.Hidden, c.Presentation);
        c.ActivityChanged(new IslandActivity { Id = "x", Kind = IslandActivityKind.Timer }, peek: true);
        Assert.Equal(IslandPresentation.Compact, c.Presentation);
        c.ActivityChanged(null, peek: false);
        Assert.Equal(IslandPresentation.Hidden, c.Presentation);
    }

    [Fact]
    public void AlwaysVisible_stays_expanded()
    {
        var (c, t) = Create(InteractionMode.AlwaysVisible);
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
        c.PointerEntered();
        c.PointerExited();
        t.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
    }

    [Fact]
    public void Peek_expands_temporarily()
    {
        var (c, t) = Create(InteractionMode.Hover);
        c.ActivityChanged(new IslandActivity { Id = "n", Kind = IslandActivityKind.Notification, RequestsPeek = true }, true);
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
        t.Advance(TimeSpan.FromSeconds(3.1));
        Assert.Equal(IslandPresentation.Compact, c.Presentation);
    }

    [Fact]
    public void Paused_ignores_hover_and_non_critical_peeks_but_allows_critical()
    {
        var (c, _) = Create(InteractionMode.Hover);
        c.SetPaused(true);
        c.PointerEntered();
        Assert.Equal(IslandPresentation.Compact, c.Presentation);

        c.ActivityChanged(new IslandActivity { Id = "n", Kind = IslandActivityKind.Notification, RequestsPeek = true, Priority = IslandPriority.High }, true);
        Assert.Equal(IslandPresentation.Compact, c.Presentation);

        c.ActivityChanged(new IslandActivity { Id = "r", Kind = IslandActivityKind.Recording, RequestsPeek = true, Priority = IslandPriority.Critical }, true);
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
    }

    [Fact]
    public void User_hidden_wins_over_everything()
    {
        var (c, _) = Create(InteractionMode.AlwaysVisible);
        c.SetUserHidden(true);
        Assert.Equal(IslandPresentation.Hidden, c.Presentation);
        c.Clicked();
        Assert.Equal(IslandPresentation.Hidden, c.Presentation);
        c.SetUserHidden(false);
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
    }

    [Fact]
    public void Raises_presentation_changed_once_per_transition()
    {
        var (c, _) = Create(InteractionMode.Hover);
        var events = new List<(IslandPresentation, IslandPresentation)>();
        c.PresentationChanged += (_, e) => events.Add((e.Previous, e.Current));
        c.PointerEntered();
        c.PointerEntered();
        c.Collapse();
        Assert.Equal([(IslandPresentation.Compact, IslandPresentation.Expanded), (IslandPresentation.Expanded, IslandPresentation.Compact)], events);
    }

    [Fact]
    public void Held_panel_survives_pointer_exit_and_collapses_after_release()
    {
        var (c, t) = Create(InteractionMode.Hover);
        c.PointerEntered();
        c.Clicked();
        c.SetHeld(true);
        c.PointerExited();
        t.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(IslandPresentation.Panel, c.Presentation);

        c.SetHeld(false);
        t.Advance(TimeSpan.FromMilliseconds(600));
        Assert.Equal(IslandPresentation.Compact, c.Presentation);
    }

    [Fact]
    public void Explicit_collapse_releases_hold()
    {
        var (c, _) = Create(InteractionMode.Hover);
        c.SetHeld(true);
        Assert.Equal(IslandPresentation.Panel, c.Presentation);
        c.Collapse();
        Assert.False(c.IsHeld);
        Assert.Equal(IslandPresentation.Compact, c.Presentation);
    }

    [Fact]
    public void Drag_opens_even_in_click_mode_and_leaving_collapses()
    {
        var (c, t) = Create(InteractionMode.Click);
        c.DragEntered();
        Assert.Equal(IslandPresentation.Expanded, c.Presentation);
        c.DragExited();
        t.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(IslandPresentation.Compact, c.Presentation);
    }
}
