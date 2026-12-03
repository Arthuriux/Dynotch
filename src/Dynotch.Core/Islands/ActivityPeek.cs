namespace Dynotch.Core.Islands;

/// <summary>Decides whether a state change should make the island "peek" (expand briefly).</summary>
public static class ActivityPeek
{
    /// <summary>
    /// A newly current activity peeks when it asks to. An in-place update of the current activity peeks only when
    /// that specific post asked for it (e.g. the media module on a song change, not on timeline ticks).
    /// </summary>
    public static bool ShouldPeek(IslandStateChangedEventArgs change) =>
        change.Current is { RequestsPeek: true }
        && change.Reason is IslandStateChangeReason.Activated or IslandStateChangeReason.Updated;
}
