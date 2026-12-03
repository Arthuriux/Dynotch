namespace Dynotch.Core.Islands;

public enum IslandStateChangeReason
{
    Activated,
    Updated,
    Expired,
    Dismissed,
    Cleared,
}

public sealed class IslandStateChangedEventArgs(
    IslandActivity? previous,
    IslandActivity? current,
    IslandStateChangeReason reason) : EventArgs
{
    public IslandActivity? Previous { get; } = previous;
    public IslandActivity? Current { get; } = current;
    public IslandStateChangeReason Reason { get; } = reason;
}
