using Dynotch.Core.Hotkeys;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

namespace Dynotch.App.Platform;

/// <summary>Registration result of one shortcut, shown in Settings.</summary>
public enum HotkeyState
{
    Registered,
    Disabled,

    /// <summary>The feature arrives in a later phase.</summary>
    Unavailable,

    /// <summary>Another app (or Windows) already uses the combination.</summary>
    InUse,

    /// <summary>Same combination as another Dynotch action.</summary>
    Conflict,
}

/// <summary>
/// Global shortcuts through <c>RegisterHotKey</c> (WM_HOTKEY is delivered to the island window). Re-registers on
/// settings changes and can be suspended while the user records a new combination.
/// </summary>
internal sealed class HotkeyService : IDisposable
{
    private const int BaseId = 0x4D00;

    private readonly SettingsService _settings;
    private readonly DispatcherQueue _ui;
    private readonly ILogger _logger;
    private readonly Dictionary<HotkeyAction, HotkeyState> _states = [];
    private readonly HashSet<int> _registered = [];
    private nint _hwnd;
    private WindowSubclass? _subclass;
    private bool _suspended;

    public HotkeyService(SettingsService settings, DispatcherQueue ui, ILogger<HotkeyService> logger)
    {
        _settings = settings;
        _ui = ui;
        _logger = logger;
    }

    /// <summary>A shortcut was pressed (raised on the UI thread).</summary>
    public event EventHandler<HotkeyAction>? Pressed;

    /// <summary>Registration states changed.</summary>
    public event EventHandler? StatesChanged;

    public HotkeyState GetState(HotkeyAction action) => _states.GetValueOrDefault(action, HotkeyState.Disabled);

    public void Attach(nint hwnd, WindowSubclass subclass)
    {
        _hwnd = hwnd;
        _subclass = subclass;
        subclass.MessageReceived += OnMessage;
        _settings.Changed += (_, e) =>
        {
            if (e.Previous.Hotkeys != e.Current.Hotkeys)
            {
                _ui.TryEnqueue(RegisterAll);
            }
        };
        RegisterAll();
    }

    /// <summary>Stops listening (e.g. while recording a combination in Settings).</summary>
    public void Suspend()
    {
        _suspended = true;
        UnregisterAll();
    }

    public void Resume()
    {
        _suspended = false;
        RegisterAll();
    }

    private void RegisterAll()
    {
        UnregisterAll();
        _states.Clear();
        var s = _settings.Current.Hotkeys;
        var conflicts = HotkeyBindings.Conflicts(s);

        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var hotkey = Hotkey.Parse(HotkeyBindings.Get(s, action));
            if (!HotkeyBindings.Available.Contains(action))
            {
                _states[action] = HotkeyState.Unavailable;
            }
            else if (!s.Enabled || hotkey is null || _suspended)
            {
                _states[action] = HotkeyState.Disabled;
            }
            else if (conflicts.Contains(action))
            {
                _states[action] = HotkeyState.Conflict;
            }
            else
            {
                var id = BaseId + (int)action;
                if (Native.RegisterHotKey(_hwnd, id, (uint)hotkey.Modifiers | Native.MOD_NOREPEAT, (uint)hotkey.Key))
                {
                    _registered.Add(id);
                    _states[action] = HotkeyState.Registered;
                }
                else
                {
                    _states[action] = HotkeyState.InUse;
                    _logger.LogInformation("Shortcut {Hotkey} for {Action} is already in use.", hotkey, action);
                }
            }
        }

        StatesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered)
        {
            Native.UnregisterHotKey(_hwnd, id);
        }

        _registered.Clear();
    }

    private void OnMessage(object? sender, WindowMessageEventArgs e)
    {
        if (e.Message != Native.WM_HOTKEY)
        {
            return;
        }

        var action = (HotkeyAction)((int)e.WParam - BaseId);
        if (Enum.IsDefined(action))
        {
            e.Handled = true;
            Pressed?.Invoke(this, action);
        }
    }

    public void Dispose()
    {
        UnregisterAll();
        if (_subclass is not null)
        {
            _subclass.MessageReceived -= OnMessage;
        }
    }
}
