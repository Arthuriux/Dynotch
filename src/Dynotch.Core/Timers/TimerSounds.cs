namespace Dynotch.Core.Timers;

/// <summary>Sounds a finished timer can play: silence or one of the alarm sounds that ship with Windows.</summary>
public static class TimerSounds
{
    public const string None = "None";

    public static IReadOnlyList<string> All { get; } =
        [None, .. Enumerable.Range(1, 10).Select(i => $"Alarm{i:00}")];

    public static string Normalize(string? sound) =>
        All.FirstOrDefault(s => string.Equals(s, sound?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Alarm01";

    /// <summary>The Windows sound file for a sound name (null for silence).</summary>
    public static string? FilePath(string sound, string windowsFolder) =>
        Normalize(sound) is var s && s == None ? null : Path.Combine(windowsFolder, "Media", s + ".wav");
}
