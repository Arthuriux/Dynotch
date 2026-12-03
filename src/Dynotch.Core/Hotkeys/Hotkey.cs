using System.Globalization;

namespace Dynotch.Core.Hotkeys;

/// <summary>Modifier flags (values match Win32 MOD_ALT/MOD_CONTROL/MOD_SHIFT/MOD_WIN).</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>A global key combination: modifiers + one virtual-key code.</summary>
public sealed record Hotkey(HotkeyModifiers Modifiers, int Key)
{
    private static readonly Dictionary<int, string> Names = BuildNames();
    private static readonly Dictionary<string, int> Codes = Names.ToDictionary(p => p.Value, p => p.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Valid when it has Ctrl, Alt or Win (Shift alone would steal normal typing) and a named, non-modifier key.
    /// </summary>
    public bool IsValid =>
        (Modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0
        && Names.ContainsKey(Key);

    /// <summary>"Ctrl+Alt+Space" (stable, culture-invariant; used for storage and display).</summary>
    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(Names.TryGetValue(Key, out var name) ? name : "0x" + Key.ToString("X2", CultureInfo.InvariantCulture));
        return string.Join('+', parts);
    }

    /// <summary>Parses "Ctrl+Alt+Space". Returns null for empty/invalid text.</summary>
    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var modifiers = HotkeyModifiers.None;
        int? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL": modifiers |= HotkeyModifiers.Control; break;
                case "ALT": modifiers |= HotkeyModifiers.Alt; break;
                case "SHIFT": modifiers |= HotkeyModifiers.Shift; break;
                case "WIN" or "WINDOWS": modifiers |= HotkeyModifiers.Win; break;
                default:
                    if (key is not null || !Codes.TryGetValue(raw, out var code))
                    {
                        return null; // two keys, or unknown key name
                    }

                    key = code;
                    break;
            }
        }

        if (key is null)
        {
            return null;
        }

        var hotkey = new Hotkey(modifiers, key.Value);
        return hotkey.IsValid ? hotkey : null;
    }

    /// <summary>True for virtual keys that are only modifiers (Shift, Ctrl, Alt, Win in any variant).</summary>
    public static bool IsModifierKey(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);

    public static bool IsNamedKey(int vk) => Names.ContainsKey(vk);

    private static Dictionary<int, string> BuildNames()
    {
        var names = new Dictionary<int, string>();
        for (var c = 'A'; c <= 'Z'; c++) names[c] = c.ToString();
        for (var d = 0; d <= 9; d++) names[0x30 + d] = d.ToString(CultureInfo.InvariantCulture);
        for (var f = 1; f <= 24; f++) names[0x6F + f] = "F" + f.ToString(CultureInfo.InvariantCulture);
        for (var n = 0; n <= 9; n++) names[0x60 + n] = "Num" + n.ToString(CultureInfo.InvariantCulture);
        names[0x20] = "Space";
        names[0x0D] = "Enter";
        names[0x09] = "Tab";
        names[0x08] = "Backspace";
        names[0x2E] = "Delete";
        names[0x2D] = "Insert";
        names[0x24] = "Home";
        names[0x23] = "End";
        names[0x21] = "PageUp";
        names[0x22] = "PageDown";
        names[0x25] = "Left";
        names[0x26] = "Up";
        names[0x27] = "Right";
        names[0x28] = "Down";
        names[0xBA] = ";";
        names[0xBB] = "=";
        names[0xBC] = ",";
        names[0xBD] = "-";
        names[0xBE] = ".";
        names[0xBF] = "/";
        names[0xC0] = "`";
        names[0xDB] = "[";
        names[0xDC] = "\\";
        names[0xDD] = "]";
        names[0xDE] = "'";
        return names;
    }
}
