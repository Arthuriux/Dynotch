namespace Dynotch.Core.ControlCenter;

/// <summary>System actions (spec §30) and shortcuts of the control center (spec §19).</summary>
public enum SystemAction
{
    Lock,
    Sleep,
    Shutdown,
    Restart,
    SignOut,
    Screenshot,
    OpenSettings,
    OpenTaskManager,
    OpenExplorer,
    OpenSoundSettings,
    OpenCameraSettings,
    OpenMicrophoneSettings,
    OpenNetworkSettings,
    OpenBluetoothSettings,
    OpenDisplaySettings,
}

public enum RadioKind
{
    WiFi,
    Bluetooth,
}

public static class SystemActions
{
    /// <summary>Actions that close apps or the session: they ask first when the user wants it (spec §30).</summary>
    public static bool IsDangerous(SystemAction action) =>
        action is SystemAction.Shutdown or SystemAction.Restart or SystemAction.SignOut;
}

/// <summary>Brightness, dark mode, radios and system actions. Implemented with Windows APIs in the app.</summary>
public interface ISystemControls
{
    /// <summary>Current brightness 0..100, or null when no display lets Windows change it.</summary>
    Task<int?> GetBrightnessAsync(CancellationToken cancellationToken = default);

    Task<bool> SetBrightnessAsync(int percent, CancellationToken cancellationToken = default);

    /// <summary>Apps and Windows in dark mode; null when unknown.</summary>
    bool? IsDarkMode();

    bool SetDarkMode(bool dark);

    /// <summary>On/off, or null when there is no such radio or Windows does not allow apps to change it.</summary>
    Task<bool?> GetRadioAsync(RadioKind kind, CancellationToken cancellationToken = default);

    Task<bool> SetRadioAsync(RadioKind kind, bool on, CancellationToken cancellationToken = default);

    /// <summary>Runs an action now (confirmation is the caller's job). False when Windows refused it.</summary>
    bool Execute(SystemAction action);
}
