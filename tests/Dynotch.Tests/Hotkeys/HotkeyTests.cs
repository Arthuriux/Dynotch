using Dynotch.Core.Diagnostics;
using Dynotch.Core.Hotkeys;
using Dynotch.Core.Settings;

namespace Dynotch.Tests.Hotkeys;

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+Space", HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x20)]
    [InlineData("alt + ctrl + v", HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x56)]
    [InlineData("Win+Shift+F12", HotkeyModifiers.Win | HotkeyModifiers.Shift, 0x7B)]
    [InlineData("Ctrl+5", HotkeyModifiers.Control, 0x35)]
    public void Parses_valid_combinations(string text, HotkeyModifiers mods, int key)
    {
        var h = Hotkey.Parse(text)!;
        Assert.Equal(mods, h.Modifiers);
        Assert.Equal(key, h.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Space")]           // no modifier
    [InlineData("Shift+A")]         // Shift alone would block typing
    [InlineData("Ctrl+Alt")]        // no key
    [InlineData("Ctrl+A+B")]        // two keys
    [InlineData("Ctrl+Banana")]     // unknown key
    public void Rejects_invalid_combinations(string text) => Assert.Null(Hotkey.Parse(text));

    [Fact]
    public void Formats_in_canonical_order_and_roundtrips()
    {
        var h = new Hotkey(HotkeyModifiers.Win | HotkeyModifiers.Shift | HotkeyModifiers.Alt | HotkeyModifiers.Control, 0x4D);
        Assert.Equal("Ctrl+Alt+Shift+Win+M", h.ToString());
        Assert.Equal(h, Hotkey.Parse(h.ToString()));
    }

    [Fact]
    public void Modifier_keys_are_recognized()
    {
        Assert.True(Hotkey.IsModifierKey(0xA2)); // LCtrl
        Assert.True(Hotkey.IsModifierKey(0x5B)); // LWin
        Assert.False(Hotkey.IsModifierKey(0x41));
    }
}

public class HotkeyBindingsTests
{
    [Fact]
    public void Defaults_follow_the_spec_and_have_no_conflicts()
    {
        var s = new HotkeySettings();
        Assert.Equal("Ctrl+Alt+Space", HotkeyBindings.Get(s, HotkeyAction.OpenIsland));
        Assert.Equal("Ctrl+Alt+V", HotkeyBindings.Get(s, HotkeyAction.Clipboard));
        Assert.Empty(HotkeyBindings.Conflicts(s));
    }

    [Fact]
    public void Detects_conflicts_case_insensitively()
    {
        var s = HotkeyBindings.With(new HotkeySettings(), HotkeyAction.Widgets, "ctrl+alt+v");
        Assert.Equal(new HashSet<HotkeyAction> { HotkeyAction.Clipboard, HotkeyAction.Widgets }, HotkeyBindings.Conflicts(s));
    }

    [Fact]
    public void Normalizer_canonicalizes_and_blanks_invalid()
    {
        var s = new AppSettings { Hotkeys = new HotkeySettings { Media = "alt+ctrl+m", Files = "Shift+Q" } };
        var n = SettingsNormalizer.Normalize(s);
        Assert.Equal("Ctrl+Alt+M", n.Hotkeys.Media);
        Assert.Equal(string.Empty, n.Hotkeys.Files);
        Assert.Equal(new AppSettings(), SettingsNormalizer.Normalize(new AppSettings()));
    }
}

public class DiagnosticsSanitizerTests
{
    private readonly DiagnosticsSanitizer _s = new(@"C:\Users\Arturo", "Arturo");

    [Fact]
    public void Removes_profile_path_and_user_name()
    {
        var text = _s.Sanitize(@"Failed to open C:\Users\Arturo\Documents\x.txt for arturo");
        Assert.Equal(@"Failed to open %USERPROFILE%\Documents\x.txt for [user]", text);
    }

    [Fact]
    public void Removes_emails_sids_ips_and_tokens()
    {
        var text = _s.Sanitize("mail me@example.com sid S-1-5-21-123-456-789-1001 ip 192.168.1.20 key 3F2504E04F8911D39A0C0305E82C3301aa");
        Assert.DoesNotContain("example.com", text);
        Assert.DoesNotContain("S-1-5-21", text);
        Assert.DoesNotContain("192.168", text);
        Assert.DoesNotContain("3F2504E0", text);
        Assert.Contains("[email]", text);
        Assert.Contains("[sid]", text);
        Assert.Contains("[ip]", text);
        Assert.Contains("[token]", text);
    }

    [Fact]
    public void Keeps_ordinary_log_text()
    {
        const string line = "2026-11-30 01:00:00.123 -06:00 [INFO] Dynotch.App.App: Startup complete. Version 0.6.0.0";
        Assert.Equal(line, _s.Sanitize(line));
    }

    [Fact]
    public void Short_user_names_are_not_replaced_everywhere()
    {
        var s = new DiagnosticsSanitizer(null, "Al");
        Assert.Equal("Alpha Al", s.Sanitize("Alpha Al"));
    }
}
