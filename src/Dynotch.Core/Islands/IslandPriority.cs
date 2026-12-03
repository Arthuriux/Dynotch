namespace Dynotch.Core.Islands;

/// <summary>
/// Relative importance of an <see cref="IslandActivity"/>. Higher values preempt lower ones.
/// </summary>
/// <remarks>Examples: recording = Critical, Discord call = High, new song = Normal, weather = Low.</remarks>
public enum IslandPriority
{
    Background = 0,
    Low = 1,
    Normal = 2,
    High = 3,
    Critical = 4,
}
