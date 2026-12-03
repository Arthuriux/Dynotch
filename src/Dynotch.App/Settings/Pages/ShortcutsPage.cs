using Dynotch.App.Platform;
using Dynotch.Core.Hotkeys;
using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace Dynotch.App.Settings.Pages;

/// <summary>Global shortcuts (spec §46): enable/disable and record a new combination per action.</summary>
public sealed class ShortcutsPage : SettingsPageBase
{
    private readonly HotkeyService _hotkeys;
    private readonly Dictionary<HotkeyAction, TextBlock> _stateLabels = [];
    private readonly InfoBar _error = new() { IsOpen = false, Severity = InfoBarSeverity.Warning, IsClosable = true };

    public ShortcutsPage() : base("Section_Shortcuts")
    {
        _hotkeys = App.Services.GetRequiredService<HotkeyService>();
        var keys = Current.Hotkeys;

        Header("Keys_Header");
        Card("Keys_Enabled", Toggle(keys.Enabled, on => Update(s => s with { Hotkeys = s.Hotkeys with { Enabled = on } })), "Keys_Enabled_Desc");
        Paragraph(Loc.Get("Keys_Hint"));
        Add(_error);

        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            AddRow(action);
        }

        Add(new StackPanel
        {
            Margin = new Thickness(0, 12, 0, 0),
            Children = { ActionButton("Keys_Reset", () => { Update(s => s with { Hotkeys = new HotkeySettings() }); RequestReload(); }) },
        });

        _hotkeys.StatesChanged += OnStatesChanged;
        Unloaded += (_, _) =>
        {
            _hotkeys.StatesChanged -= OnStatesChanged;
            _hotkeys.Resume(); // never leave shortcuts suspended
        };
        RefreshStates();
    }

    private void AddRow(HotkeyAction action)
    {
        var available = HotkeyBindings.Available.Contains(action);
        var recorder = new TextBox
        {
            IsReadOnly = true,
            Width = 220,
            Text = Display(HotkeyBindings.Get(Current.Hotkeys, action)),
            IsEnabled = available,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(recorder, Loc.Get($"Keys_{action}"));

        recorder.GotFocus += (_, _) =>
        {
            _hotkeys.Suspend(); // so the current combination can be pressed again without triggering it
            recorder.Text = Loc.Get("Keys_Press");
        };
        recorder.LostFocus += (_, _) =>
        {
            recorder.Text = Display(HotkeyBindings.Get(Current.Hotkeys, action));
            _hotkeys.Resume();
        };
        recorder.KeyDown += (_, e) => OnRecorderKey(action, recorder, e);

        var state = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Width = 150, TextAlignment = TextAlignment.Right };
        _stateLabels[action] = state;

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        right.Children.Add(state);
        right.Children.Add(recorder);
        Card($"Keys_{action}", right);
    }

    private void OnRecorderKey(HotkeyAction action, TextBox recorder, KeyRoutedEventArgs e)
    {
        e.Handled = true;
        var vk = (int)e.Key;
        var mods = CurrentModifiers();

        if (e.Key == VirtualKey.Escape && mods == HotkeyModifiers.None)
        {
            Blur(recorder, action);
            return;
        }

        if ((e.Key is VirtualKey.Back or VirtualKey.Delete) && mods == HotkeyModifiers.None)
        {
            Save(action, string.Empty);
            Blur(recorder, action);
            return;
        }

        if (Hotkey.IsModifierKey(vk) || e.Key is VirtualKey.LeftWindows or VirtualKey.RightWindows)
        {
            recorder.Text = ModifierText(mods) + " + …";
            return;
        }

        var hotkey = new Hotkey(mods, vk);
        if (!hotkey.IsValid)
        {
            _error.Message = Loc.Get("Keys_Invalid");
            _error.IsOpen = true;
            return;
        }

        _error.IsOpen = false;
        Save(action, hotkey.ToString());
        Blur(recorder, action);
    }

    private void Save(HotkeyAction action, string value) =>
        Update(s => s with { Hotkeys = HotkeyBindings.With(s.Hotkeys, action, value) });

    private static HotkeyModifiers CurrentModifiers()
    {
        static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
        var mods = HotkeyModifiers.None;
        if (Down(VirtualKey.Control)) mods |= HotkeyModifiers.Control;
        if (Down(VirtualKey.Menu)) mods |= HotkeyModifiers.Alt;
        if (Down(VirtualKey.Shift)) mods |= HotkeyModifiers.Shift;
        if (Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows)) mods |= HotkeyModifiers.Win;
        return mods;
    }

    private void Blur(TextBox recorder, HotkeyAction action)
    {
        // Moving focus away triggers LostFocus, which restores the text and resumes the shortcuts.
        recorder.IsEnabled = false;
        recorder.IsEnabled = true;
        recorder.Text = Display(HotkeyBindings.Get(Current.Hotkeys, action));
        _hotkeys.Resume();
    }

    private static string ModifierText(HotkeyModifiers mods)
    {
        var parts = new List<string>();
        if (mods.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (mods.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (mods.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        return string.Join(" + ", parts);
    }

    private static string Display(string value) =>
        string.IsNullOrEmpty(value) ? Loc.Get("Keys_None") : value.Replace("+", " + ");

    private void OnStatesChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshStates);

    private void RefreshStates()
    {
        foreach (var (action, label) in _stateLabels)
        {
            var state = _hotkeys.GetState(action);
            label.Text = Loc.Get($"Keys_State_{state}");
            label.Foreground = state switch
            {
                HotkeyState.Registered => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 108, 203, 95)),
                HotkeyState.InUse or HotkeyState.Conflict => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 252, 185, 0)),
                _ => (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            };
        }
    }
}
