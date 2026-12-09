using Dynotch.Core.Displays;
using Dynotch.Core.Islands;
using Dynotch.Core.Layout;

namespace Dynotch.Core.Settings;

/// <summary>Root of all persisted user settings. Immutable: use <c>with</c> to derive changes.</summary>
public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public GeneralSettings General { get; init; } = new();
    public IslandSettings Island { get; init; } = new();
    public InteractionSettings Interaction { get; init; } = new();
    public AnimationSettings Animation { get; init; } = new();
    public MediaSettings Media { get; init; } = new();
    public NotificationSettings Notifications { get; init; } = new();
    public ClipboardSettings Clipboard { get; init; } = new();
    public FileTraySettings FileTray { get; init; } = new();
    public HotkeySettings Hotkeys { get; init; } = new();
    public AppearanceSettings Appearance { get; init; } = new();
    public SystemMonitorSettings SystemMonitor { get; init; } = new();
    public RecordingSettings Recording { get; init; } = new();
    public ScreenSearchSettings ScreenSearch { get; init; } = new();
    public MusicSettings Music { get; init; } = new();
    public LyricsSettings Lyrics { get; init; } = new();
    public TransferSettings Transfer { get; init; } = new();
    public BrowserSettings Browser { get; init; } = new();
    public DiscordSettings Discord { get; init; } = new();
    public TimerSettings Timers { get; init; } = new();
    public ControlCenterSettings ControlCenter { get; init; } = new();
    public PrivacyIndicatorSettings Privacy { get; init; } = new();
    public BluetoothSettings Bluetooth { get; init; } = new();
}

/// <summary>Bluetooth devices and their battery (spec §17).</summary>
public sealed record BluetoothSettings
{
    public bool Enabled { get; init; } = true;

    /// <summary>"ROG Cetra connected" / "… disconnected" in the island.</summary>
    public bool NotifyConnections { get; init; } = true;

    /// <summary>Warn once when a connected device's battery drops to <see cref="LowBatteryPercent"/>.</summary>
    public bool LowBatteryAlert { get; init; } = true;

    public int LowBatteryPercent { get; init; } = 15;
}

/// <summary>Microphone / camera in-use indicators (spec §16). Local only: reads what Windows already records.</summary>
public sealed record PrivacyIndicatorSettings
{
    public bool Enabled { get; init; } = true;

    /// <summary>Open the island briefly when an app starts using the microphone or camera.</summary>
    public bool PeekOnStart { get; init; } = true;
}

/// <summary>Control center, audio output and system actions (spec §18, §19, §30).</summary>
public sealed record ControlCenterSettings
{
    /// <summary>Show volume changes (keys, other apps) in the island.</summary>
    public bool ShowVolumeInIsland { get; init; } = true;

    /// <summary>Ask before shutting down, restarting or signing out.</summary>
    public bool ConfirmDangerousActions { get; init; } = true;
}

/// <summary>Timers, alarms and Pomodoro (spec §27).</summary>
public sealed record TimerSettings
{
    public int FocusMinutes { get; init; } = 25;
    public int ShortBreakMinutes { get; init; } = 5;
    public int LongBreakMinutes { get; init; } = 15;

    /// <summary>A long break after this many focus periods.</summary>
    public int LongBreakEvery { get; init; } = 4;

    /// <summary>Start the next Pomodoro phase by itself when one ends.</summary>
    public bool AutoStartNext { get; init; } = true;

    /// <summary>"None", or one of Windows' alarm sounds ("Alarm01".."Alarm10").</summary>
    public string Sound { get; init; } = "Alarm01";

    /// <summary>Also show a Windows notification when a timer ends (seen even with the island hidden).</summary>
    public bool SystemNotification { get; init; } = true;

    /// <summary>Quick countdown presets in minutes (panel buttons).</summary>
    public IReadOnlyList<int> Presets { get; init; } = DefaultPresets;

    /// <summary>Shared instance: records compare lists by reference, so defaults must be the same object.</summary>
    public static IReadOnlyList<int> DefaultPresets { get; } = [1, 5, 10, 15, 30];
}

/// <summary>Optional Discord voice controls (spec §33). Off by default.</summary>
public sealed record DiscordSettings
{
    public bool Enabled { get; init; }

    /// <summary>Client ID of the user's own Discord application (the secret is stored encrypted, not here).</summary>
    public string ClientId { get; init; } = string.Empty;

    /// <summary>Redirect URI registered in the Discord application (needed for the token exchange).</summary>
    public string RedirectUri { get; init; } = "http://127.0.0.1";
}

/// <summary>Phone ↔ PC transfers on the local network (spec §32).</summary>
public sealed record TransferSettings
{
    /// <summary>Session lifetime (1–60 min).</summary>
    public int LifetimeMinutes { get; init; } = 10;

    /// <summary>Maximum size per file (1–20480 MB).</summary>
    public int MaxSizeMB { get; init; } = 2048;

    /// <summary>TCP port; 0 = a random free port each session.</summary>
    public int Port { get; init; }

    /// <summary>Folder for received files; empty = Downloads\Dynotch.</summary>
    public string SaveFolder { get; init; } = string.Empty;

    /// <summary>Also put received files in the island's file tray.</summary>
    public bool AddToTray { get; init; } = true;
}

/// <summary>Browser downloads extension (spec §31).</summary>
public sealed record BrowserSettings
{
    /// <summary>Show browser downloads in the island (needs the extension).</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>Song recognition (spec §10).</summary>
public sealed record MusicSettings
{
    /// <summary>Online provider id ("audd"); empty = none. Off by default: it sends audio to the Internet (spec §43).</summary>
    public string OnlineProvider { get; init; } = string.Empty;

    /// <summary>Without an online provider, name what a media app reports through Windows (offline).</summary>
    public bool UseMediaSession { get; init; } = true;

    /// <summary>Seconds of audio sent to the online provider (5–20).</summary>
    public int ListenSeconds { get; init; } = 8;

    public bool KeepHistory { get; init; } = true;
}

public enum LyricsAlignment { Left, Center, Right }

/// <summary>Synced lyrics (spec §9).</summary>
public sealed record LyricsSettings
{
    public bool Enabled { get; init; } = true;

    /// <summary>Folder searched for .lrc files; empty = Music\Lyrics.</summary>
    public string LocalFolder { get; init; } = string.Empty;

    /// <summary>Look lyrics up online (LRCLIB). Off by default: it sends title, artist and album to the Internet (spec §43).</summary>
    public bool OnlineProvider { get; init; }

    /// <summary>Text size of the active line in points (12–28).</summary>
    public double FontSize { get; init; } = 16;

    public LyricsAlignment Alignment { get; init; } = LyricsAlignment.Center;

    /// <summary>Tint the lyrics background with the album art's dominant color.</summary>
    public bool DynamicBackground { get; init; } = true;
}

public sealed record ScreenSearchSettings
{
    /// <summary>OCR language (BCP-47); empty = the Windows profile languages.</summary>
    public string OcrLanguage { get; init; } = string.Empty;

    /// <summary>Where "Save image" writes PNGs; empty = Pictures\Dynotch.</summary>
    public string SaveFolder { get; init; } = string.Empty;

    /// <summary>Engine for "Search the web" (only used when the user clicks it).</summary>
    public WebSearchEngine SearchEngine { get; init; } = WebSearchEngine.Bing;
}

public enum WebSearchEngine
{
    Bing,
    Google,
    DuckDuckGo,
}

public sealed record RecordingSettings
{
    /// <summary>What the recording shortcut captures.</summary>
    public Dynotch.Core.Recording.CaptureTarget Target { get; init; } = Dynotch.Core.Recording.CaptureTarget.CurrentScreen;

    public Dynotch.Core.Recording.CaptureAudio Audio { get; init; } = Dynotch.Core.Recording.CaptureAudio.System;

    /// <summary>30 or 60.</summary>
    public int FrameRate { get; init; } = 30;

    public Dynotch.Core.Recording.RecordingQuality Quality { get; init; } = Dynotch.Core.Recording.RecordingQuality.High;

    public bool ShowCursor { get; init; } = true;

    /// <summary>Where videos are saved; empty = Videos\Dynotch.</summary>
    public string OutputFolder { get; init; } = string.Empty;

    /// <summary>Microphone endpoint id; empty = the Windows default microphone.</summary>
    public string MicrophoneId { get; init; } = string.Empty;

    /// <summary>Spec §14: after recording, show the library.</summary>
    public bool OpenLibraryAfterRecording { get; init; } = true;
}

public sealed record SystemMonitorSettings
{
    /// <summary>Sampling interval while a monitor view is visible (1, 2 or 5 s).</summary>
    public int IntervalSeconds { get; init; } = 1;

    // Metrics shown in the combined "System" widget.
    public bool ShowCpu { get; init; } = true;
    public bool ShowRam { get; init; } = true;
    public bool ShowGpu { get; init; } = true;
    public bool ShowDisk { get; init; } = true;
    public bool ShowNetwork { get; init; } = true;

    /// <summary>Ping an external host for latency. Off by default: it sends traffic to the Internet (spec §43).</summary>
    public bool LatencyEnabled { get; init; }

    public string LatencyHost { get; init; } = "1.1.1.1";
}

public sealed record AppearanceSettings
{
    /// <summary>Active island theme (built-in id or a custom theme id).</summary>
    public string ThemeId { get; init; } = Dynotch.Core.Themes.BuiltInThemes.DefaultId;

    /// <summary>Look of the settings window itself (not the island).</summary>
    public SettingsWindowLook SettingsWindow { get; init; } = new();
}

/// <summary>Light/dark for the settings window. <see cref="Island"/> paints it with the active island theme.</summary>
public enum SettingsWindowStyle { System, Light, Dark, Island }

/// <summary>Window background: Windows 11 materials or a plain color.</summary>
public enum SettingsWindowBackdrop { Mica, MicaAlt, Acrylic, Solid }

/// <summary>Where the section list goes: on the left, as a bar on top, or as icons only.</summary>
public enum SettingsWindowNavigation { Left, Top, Icons }

public sealed record SettingsWindowLook
{
    public SettingsWindowStyle Style { get; init; } = SettingsWindowStyle.System;
    public SettingsWindowBackdrop Backdrop { get; init; } = SettingsWindowBackdrop.Mica;
    public SettingsWindowNavigation Navigation { get; init; } = SettingsWindowNavigation.Left;

    /// <summary>Use the island theme accent (toggles, sliders, selection) instead of the Windows accent.</summary>
    public bool IslandAccent { get; init; }

    /// <summary>Tighter cards and menu.</summary>
    public bool Compact { get; init; }
}

/// <summary>Global shortcuts ("Ctrl+Alt+Space"; empty = disabled). Defaults from spec §46.</summary>
public sealed record HotkeySettings
{
    public bool Enabled { get; init; } = true;
    public string OpenIsland { get; init; } = "Ctrl+Alt+Space";
    public string Media { get; init; } = "Ctrl+Alt+M";
    public string Clipboard { get; init; } = "Ctrl+Alt+V";
    public string Widgets { get; init; } = "Ctrl+Alt+W";
    public string Files { get; init; } = "Ctrl+Alt+B";
    public string Recording { get; init; } = "Ctrl+Alt+R";
    public string ScreenSearch { get; init; } = "Ctrl+Alt+S";
    public string Timer { get; init; } = "Ctrl+Alt+T";
}

public sealed record FileTraySettings
{
    /// <summary>Accept files dragged onto the island.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Remember the tray (paths only) after Dynotch closes. Off: it lives while the app runs.</summary>
    public bool KeepBetweenSessions { get; init; }
}

public sealed record ClipboardSettings
{
    public const int MinLimit = 10, MaxLimit = 5000;

    /// <summary>Keep a local history of copied items.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Maximum number of unpinned items (50/100/250/500 or custom).</summary>
    public int Limit { get; init; } = 100;

    /// <summary>Store the whole history on disk; when off only pinned items survive a restart (like Windows).</summary>
    public bool KeepHistory { get; init; }

    public bool CaptureImages { get; init; } = true;

    public bool CaptureFiles { get; init; } = true;

    /// <summary>Briefly show "Copied" in the island.</summary>
    public bool PeekOnCopy { get; init; } = true;
}

public enum NotificationTextSize { Normal, Large, ExtraLarge }

/// <summary>App icon size in an expanded notification; <see cref="MatchText"/> follows the text size.</summary>
public enum NotificationIconSize { MatchText, Small, Medium, Large }

/// <summary>What goes behind the app icon: nothing (the icon alone), a gray tile or a tile in the theme accent.</summary>
public enum NotificationIconBackground { None, Gray, Accent }

public sealed record NotificationSettings
{
    /// <summary>Show Windows notifications in the island (read locally, never stored).</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Show the message text; when off only the app and sender are shown.</summary>
    public bool ShowPreview { get; init; } = true;

    /// <summary>Briefly expand the island when a notification arrives.</summary>
    public bool PeekOnArrival { get; init; } = true;

    /// <summary>Size of the text when a notification opens the island.</summary>
    public NotificationTextSize TextSize { get; init; } = NotificationTextSize.Large;

    public NotificationIconSize IconSize { get; init; } = NotificationIconSize.MatchText;

    public NotificationIconBackground IconBackground { get; init; } = NotificationIconBackground.None;

    /// <summary>The island opens just as large as the message needs (up to the expanded size), instead of always full size.</summary>
    public bool FitToMessage { get; init; } = true;

    /// <summary>Earlier messages of the same conversation shown above the latest one (0 = only the latest).</summary>
    public int EarlierMessages { get; init; } = 2;

    /// <summary>Open and dismiss buttons next to the message.</summary>
    public bool ShowActions { get; init; } = true;

    /// <summary>App user model ids whose notifications are ignored.</summary>
    public IReadOnlyList<string> MutedApps { get; init; } = [];

    // Value equality for the list so unchanged settings compare equal.
    public bool Equals(NotificationSettings? other) =>
        other is not null
        && Enabled == other.Enabled
        && ShowPreview == other.ShowPreview
        && PeekOnArrival == other.PeekOnArrival
        && TextSize == other.TextSize
        && IconSize == other.IconSize
        && IconBackground == other.IconBackground
        && FitToMessage == other.FitToMessage
        && EarlierMessages == other.EarlierMessages
        && ShowActions == other.ShowActions
        && MutedApps.SequenceEqual(other.MutedApps, StringComparer.OrdinalIgnoreCase);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Enabled);
        hash.Add(ShowPreview);
        hash.Add(PeekOnArrival);
        hash.Add(TextSize);
        hash.Add(IconSize);
        hash.Add(IconBackground);
        hash.Add(FitToMessage);
        hash.Add(EarlierMessages);
        hash.Add(ShowActions);
        hash.Add(MutedApps.Count);
        return hash.ToHashCode();
    }

    public bool IsMuted(string appId) => MutedApps.Contains(appId, StringComparer.OrdinalIgnoreCase);
}

public sealed record MediaSettings
{
    /// <summary>Show the system media session in the island.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Briefly expand the island when the song changes.</summary>
    public bool PeekOnTrackChange { get; init; } = true;

    public bool ShowAlbumArt { get; init; } = true;
}

public sealed record GeneralSettings
{
    public bool StartWithWindows { get; init; }

    /// <summary>BCP-47 tag; empty = follow Windows.</summary>
    public string Language { get; init; } = string.Empty;

    /// <summary>Off by default: no network traffic unless the user opts in.</summary>
    public bool CheckForUpdates { get; init; }

    /// <summary>Last successful update check, so a restart does not ask GitHub again within the day.</summary>
    public DateTimeOffset? UpdateCheckedAt { get; init; }

    public bool FirstRunCompleted { get; init; }

    /// <summary>Set on the first run: the welcome page shows the first time the panel opens, then it is cleared.</summary>
    public bool WelcomePending { get; init; }
}

public sealed record IslandSettings
{
    public IslandAnchor Anchor { get; init; } = IslandAnchor.TopCenter;
    public IslandStyle Style { get; init; } = IslandStyle.Floating;
    public MonitorMode MonitorMode { get; init; } = MonitorMode.Primary;
    public string MonitorDeviceName { get; init; } = string.Empty;

    public double CompactWidth { get; init; } = 196;
    public double CompactHeight { get; init; } = 34;
    public double ExpandedWidth { get; init; } = 380;
    public double ExpandedHeight { get; init; } = 104;
    public double PanelWidth { get; init; } = 560;
    public double PanelHeight { get; init; } = 300;

    /// <summary>Corner radius of the expanded/panel states. The compact capsule is always fully rounded.</summary>
    public double CornerRadius { get; init; } = 26;

    public double Margin { get; init; } = 8;

    /// <summary>Uniform size multiplier applied to every state.</summary>
    public double Scale { get; init; } = 1.0;

    /// <summary>Opacity of the island surface (0.4 – 1). Opaque by default: without blur, translucency hurts legibility.</summary>
    public double Opacity { get; init; } = 1.0;

    /// <summary>Order and visibility of the panel header buttons (see <see cref="Islands.PanelButtons"/>).</summary>
    public string PanelButtons { get; init; } = Islands.PanelButtons.Default;

    /// <summary>
    /// Over a maximized window the resting island shrinks to a thin line, so what is under it (browser tabs) can be
    /// clicked; resting the pointer on the line brings it back. Activities still show as usual.
    /// </summary>
    public bool YieldToMaximized { get; init; } = true;

    /// <summary>Which apps <see cref="YieldToMaximized"/> applies to.</summary>
    public Islands.YieldApps YieldApps { get; init; } = Islands.YieldApps.Listed;

    /// <summary>Process names for <see cref="YieldApps"/>, separated by ';' (see <see cref="Islands.YieldRules"/>).</summary>
    public string YieldAppList { get; init; } = Islands.YieldRules.DefaultList;

    /// <summary>How long the pointer must rest on the thin line before the island opens.</summary>
    public int LineDelayMs { get; init; } = 400;

    /// <summary>Color of the thin line ("#RRGGBB"); empty uses the theme accent.</summary>
    public string LineColor { get; init; } = string.Empty;

    /// <summary>While Alt is held over the island, clicks go to the window under it (the island steps aside).</summary>
    public bool AltClickThrough { get; init; } = true;
}

public sealed record InteractionSettings
{
    public InteractionMode Mode { get; init; } = InteractionMode.Hover;
    public int HoverDelayMs { get; init; } = 350;
    public int DwellMs { get; init; } = 600;
    public int PeekDurationMs { get; init; } = 3000;

    public InteractionOptions ToOptions() => new()
    {
        Mode = Mode,
        HoverDelay = TimeSpan.FromMilliseconds(HoverDelayMs),
        Dwell = TimeSpan.FromMilliseconds(DwellMs),
        PeekDuration = TimeSpan.FromMilliseconds(PeekDurationMs),
    };
}

/// <summary>Target frame rate for CPU-driven renderers. Composition animations always follow the display refresh rate.</summary>
public enum FrameRateSetting
{
    Auto = 0,
    Fps30 = 30,
    Fps60 = 60,
    Fps120 = 120,
    Fps144 = 144,
    Fps165 = 165,
    Fps240 = 240,
}

public sealed record AnimationSettings
{
    /// <summary>Disables springs/morphs; state changes become short fades.</summary>
    public bool ReduceMotion { get; init; }

    /// <summary>1 = default; 2 = twice as fast.</summary>
    public double Speed { get; init; } = 1.0;

    /// <summary>
    /// Kept so older settings files still load; not shown and not used. Every island animation runs on the GPU
    /// compositor, which Windows paces at the display refresh rate and which cannot be capped per app.
    /// </summary>
    public FrameRateSetting FrameRate { get; init; } = FrameRateSetting.Auto;
}
