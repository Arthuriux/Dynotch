using Dynotch.Core.Settings;

namespace Dynotch.Core.Hotkeys;

/// <summary>What a global shortcut does.</summary>
public enum HotkeyAction
{
    OpenIsland,
    Media,
    Clipboard,
    Widgets,
    Files,
    Recording,
    ScreenSearch,
    Timer,
}

/// <summary>Helpers over <see cref="HotkeySettings"/>.</summary>
public static class HotkeyBindings
{
    /// <summary>Actions whose feature exists in this version (the others are shown as "coming soon").</summary>
    public static IReadOnlySet<HotkeyAction> Available { get; } = new HashSet<HotkeyAction>
    {
        HotkeyAction.OpenIsland, HotkeyAction.Media, HotkeyAction.Clipboard, HotkeyAction.Widgets, HotkeyAction.Files,
        HotkeyAction.Recording, HotkeyAction.ScreenSearch,
    };

    public static string Get(HotkeySettings s, HotkeyAction action) => action switch
    {
        HotkeyAction.OpenIsland => s.OpenIsland,
        HotkeyAction.Media => s.Media,
        HotkeyAction.Clipboard => s.Clipboard,
        HotkeyAction.Widgets => s.Widgets,
        HotkeyAction.Files => s.Files,
        HotkeyAction.Recording => s.Recording,
        HotkeyAction.ScreenSearch => s.ScreenSearch,
        HotkeyAction.Timer => s.Timer,
        _ => string.Empty,
    };

    /// <summary>Sets a binding ("" disables it).</summary>
    public static HotkeySettings With(HotkeySettings s, HotkeyAction action, string value) => action switch
    {
        HotkeyAction.OpenIsland => s with { OpenIsland = value },
        HotkeyAction.Media => s with { Media = value },
        HotkeyAction.Clipboard => s with { Clipboard = value },
        HotkeyAction.Widgets => s with { Widgets = value },
        HotkeyAction.Files => s with { Files = value },
        HotkeyAction.Recording => s with { Recording = value },
        HotkeyAction.ScreenSearch => s with { ScreenSearch = value },
        HotkeyAction.Timer => s with { Timer = value },
        _ => s,
    };

    /// <summary>Actions that share the same combination as another action.</summary>
    public static IReadOnlySet<HotkeyAction> Conflicts(HotkeySettings s) =>
        Enum.GetValues<HotkeyAction>()
            .Select(a => (Action: a, Key: Hotkey.Parse(Get(s, a))))
            .Where(x => x.Key is not null)
            .GroupBy(x => x.Key)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.Select(x => x.Action))
            .ToHashSet();

    /// <summary>Keeps valid combinations (normalized text) and blanks invalid ones.</summary>
    public static HotkeySettings Normalize(HotkeySettings s)
    {
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var text = Get(s, action);
            var parsed = Hotkey.Parse(text);
            var normalized = parsed?.ToString() ?? string.Empty;
            if (normalized != (text ?? string.Empty))
            {
                s = With(s, action, normalized);
            }
        }

        return s;
    }
}
