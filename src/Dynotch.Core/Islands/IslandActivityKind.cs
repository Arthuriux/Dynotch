namespace Dynotch.Core.Islands;

/// <summary>The logical state the island is presenting.</summary>
public enum IslandActivityKind
{
    Idle,
    Media,
    Notification,
    Clipboard,
    FileDrop,
    Timer,
    Recording,
    SystemEvent,
}
