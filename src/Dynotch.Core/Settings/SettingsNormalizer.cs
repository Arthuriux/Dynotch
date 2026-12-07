using Dynotch.Core.Timers;
using Dynotch.Core.Displays;
using Dynotch.Core.Islands;
using Dynotch.Core.Layout;

namespace Dynotch.Core.Settings;

/// <summary>Validates and clamps settings so corrupt or hand-edited values can never break the UI.</summary>
public static class SettingsNormalizer
{
    public const double MinWidth = 80, MaxWidth = 1600;
    public const double MinHeight = 24, MaxHeight = 1000;

    public static AppSettings Normalize(AppSettings? settings)
    {
        settings ??= new AppSettings();
        var island = settings.Island ?? new IslandSettings();
        var interaction = settings.Interaction ?? new InteractionSettings();
        var animation = settings.Animation ?? new AnimationSettings();
        var general = settings.General ?? new GeneralSettings();
        var media = settings.Media ?? new MediaSettings();
        var notifications = settings.Notifications ?? new NotificationSettings();
        var clipboard = settings.Clipboard ?? new ClipboardSettings();
        var fileTray = settings.FileTray ?? new FileTraySettings();
        var hotkeys = settings.Hotkeys ?? new HotkeySettings();
        var appearance = settings.Appearance ?? new AppearanceSettings();
        var monitor = settings.SystemMonitor ?? new SystemMonitorSettings();
        var recording = settings.Recording ?? new RecordingSettings();
        var search = settings.ScreenSearch ?? new ScreenSearchSettings();
        var music = settings.Music ?? new MusicSettings();
        var lyrics = settings.Lyrics ?? new LyricsSettings();
        var transfer = settings.Transfer ?? new TransferSettings();

        var compactW = Clamp(island.CompactWidth, MinWidth, MaxWidth, 196);
        var compactH = Clamp(island.CompactHeight, MinHeight, 80, 34);
        var expandedW = Math.Max(compactW, Clamp(island.ExpandedWidth, MinWidth, MaxWidth, 380));
        var expandedH = Math.Max(compactH, Clamp(island.ExpandedHeight, MinHeight, MaxHeight, 104));
        var panelW = Math.Max(expandedW, Clamp(island.PanelWidth, MinWidth, MaxWidth, 560));
        var panelH = Math.Max(expandedH, Clamp(island.PanelHeight, MinHeight, MaxHeight, 300));

        return settings with
        {
            SchemaVersion = AppSettings.CurrentSchemaVersion,
            General = general with
            {
                Language = SanitizeLanguage(general.Language),
            },
            Island = island with
            {
                PanelButtons = Islands.PanelButtons.Normalize(island.PanelButtons),
                Anchor = Enum.IsDefined(island.Anchor) ? island.Anchor : IslandAnchor.TopCenter,
                Style = Enum.IsDefined(island.Style) ? island.Style : IslandStyle.Floating,
                MonitorMode = Enum.IsDefined(island.MonitorMode) ? island.MonitorMode : MonitorMode.Primary,
                MonitorDeviceName = island.MonitorDeviceName?.Trim() ?? string.Empty,
                CompactWidth = compactW,
                CompactHeight = compactH,
                ExpandedWidth = expandedW,
                ExpandedHeight = expandedH,
                PanelWidth = panelW,
                PanelHeight = panelH,
                CornerRadius = Clamp(island.CornerRadius, 0, 60, 26),
                Margin = Clamp(island.Margin, 0, 200, 8),
                Scale = Clamp(island.Scale, 0.5, 2.0, 1.0),
                Opacity = Clamp(island.Opacity, 0.4, 1.0, 1.0),
            },
            Interaction = interaction with
            {
                Mode = Enum.IsDefined(interaction.Mode) ? interaction.Mode : InteractionMode.Hover,
                HoverDelayMs = Math.Clamp(interaction.HoverDelayMs, 0, 5000),
                DwellMs = Math.Clamp(interaction.DwellMs, 0, 10000),
                PeekDurationMs = Math.Clamp(interaction.PeekDurationMs, 500, 30000),
            },
            Media = media,
            Notifications = notifications with
            {
                MutedApps = SanitizeIds(notifications.MutedApps),
                EarlierMessages = Math.Clamp(notifications.EarlierMessages, 0, 3),
            },
            FileTray = fileTray,
            Hotkeys = Dynotch.Core.Hotkeys.HotkeyBindings.Normalize(hotkeys),
            SystemMonitor = monitor with
            {
                IntervalSeconds = monitor.IntervalSeconds switch { <= 1 => 1, <= 3 => 2, _ => 5 },
                LatencyHost = SanitizeHost(monitor.LatencyHost),
            },
            Transfer = transfer with
            {
                LifetimeMinutes = Math.Clamp(transfer.LifetimeMinutes, 1, 60),
                MaxSizeMB = Math.Clamp(transfer.MaxSizeMB, 1, 20480),
                Port = transfer.Port is 0 or (>= 1024 and <= 65535) ? transfer.Port : 0,
                SaveFolder = SanitizeFolder(transfer.SaveFolder),
            },
            Browser = settings.Browser ?? new BrowserSettings(),
            Timers = (settings.Timers ?? new TimerSettings()) is var timers ? timers with
            {
                FocusMinutes = Math.Clamp(timers.FocusMinutes, 1, 180),
                ShortBreakMinutes = Math.Clamp(timers.ShortBreakMinutes, 1, 60),
                LongBreakMinutes = Math.Clamp(timers.LongBreakMinutes, 1, 120),
                LongBreakEvery = Math.Clamp(timers.LongBreakEvery, 2, 12),
                Sound = TimerSounds.Normalize(timers.Sound),
                Presets = NormalizePresets(timers.Presets),
            } : new TimerSettings(),
            ControlCenter = settings.ControlCenter ?? new ControlCenterSettings(),
            Privacy = settings.Privacy ?? new PrivacyIndicatorSettings(),
            Bluetooth = (settings.Bluetooth ?? new BluetoothSettings()) is var bluetooth ? bluetooth with
            {
                LowBatteryPercent = Math.Clamp(bluetooth.LowBatteryPercent, 5, 50),
            } : new BluetoothSettings(),
            Discord = (settings.Discord ?? new DiscordSettings()) is var discord ? discord with
            {
                ClientId = discord.ClientId?.Trim() is { Length: > 0 and <= 25 } id && id.All(char.IsAsciiDigit) ? id : string.Empty,
                RedirectUri = Uri.TryCreate(discord.RedirectUri?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                    ? discord.RedirectUri!.Trim()
                    : "http://127.0.0.1",
            } : new DiscordSettings(),
            Music = music with
            {
                OnlineProvider = music.OnlineProvider?.Trim().ToLowerInvariant() is "audd" ? "audd" : string.Empty,
                ListenSeconds = Math.Clamp(music.ListenSeconds, 5, 20),
            },
            Lyrics = lyrics with
            {
                LocalFolder = SanitizeFolder(lyrics.LocalFolder),
                FontSize = double.IsFinite(lyrics.FontSize) ? Math.Clamp(lyrics.FontSize, 12, 28) : 16,
                Alignment = Enum.IsDefined(lyrics.Alignment) ? lyrics.Alignment : LyricsAlignment.Center,
            },
            ScreenSearch = search with
            {
                OcrLanguage = SanitizeLanguage(search.OcrLanguage),
                SaveFolder = SanitizeFolder(search.SaveFolder),
                SearchEngine = Enum.IsDefined(search.SearchEngine) ? search.SearchEngine : WebSearchEngine.Bing,
            },
            Recording = recording with
            {
                Target = Enum.IsDefined(recording.Target) ? recording.Target : Dynotch.Core.Recording.CaptureTarget.CurrentScreen,
                Audio = Enum.IsDefined(recording.Audio) ? recording.Audio : Dynotch.Core.Recording.CaptureAudio.System,
                Quality = Enum.IsDefined(recording.Quality) ? recording.Quality : Dynotch.Core.Recording.RecordingQuality.High,
                FrameRate = Dynotch.Core.Recording.RecordingFiles.NormalizeFrameRate(recording.FrameRate),
                OutputFolder = SanitizeFolder(recording.OutputFolder),
                MicrophoneId = recording.MicrophoneId?.Trim() is { Length: > 0 and <= 512 } mic ? mic : string.Empty,
            },
            Appearance = appearance with
            {
                ThemeId = string.IsNullOrWhiteSpace(appearance.ThemeId) ? Dynotch.Core.Themes.BuiltInThemes.DefaultId : appearance.ThemeId.Trim(),
            },
            Clipboard = clipboard with { Limit = Math.Clamp(clipboard.Limit, ClipboardSettings.MinLimit, ClipboardSettings.MaxLimit) },
            Animation = animation with
            {
                Speed = Clamp(animation.Speed, 0.25, 4.0, 1.0),
                FrameRate = Enum.IsDefined(animation.FrameRate) ? animation.FrameRate : FrameRateSetting.Auto,
            },
        };
    }

    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    /// <summary>Trims, drops empty/oversized entries and duplicates; caps the list.</summary>
    private static IReadOnlyList<string> SanitizeIds(IReadOnlyList<string>? ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return [];
        }

        return ids.Where(i => !string.IsNullOrWhiteSpace(i) && i.Length <= 512)
            .Select(i => i.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(500)
            .ToArray();
    }

    /// <summary>An absolute local folder path, or empty (= default folder).</summary>
    private static string SanitizeFolder(string? folder)
    {
        var f = folder?.Trim() ?? string.Empty;
        try
        {
            return f.Length is > 0 and <= 240 && Path.IsPathFullyQualified(f) && f.IndexOfAny(Path.GetInvalidPathChars()) < 0
                ? f
                : string.Empty;
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }

    /// <summary>A host name or IP literal only (no URLs, spaces or schemes).</summary>
    private static string SanitizeHost(string? host)
    {
        var h = host?.Trim() ?? string.Empty;
        return h.Length is > 0 and <= 253 && Uri.CheckHostName(h) != UriHostNameType.Unknown ? h : "1.1.1.1";
    }

    private static string SanitizeLanguage(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return string.Empty;
        }

        tag = tag.Trim();
        // Only accept simple BCP-47 shapes like "es", "pt-BR", "zh-Hans".
        return tag.Length <= 16 && tag.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? tag : string.Empty;
    }

    /// <summary>1..1440 minutes, distinct, sorted, at most 6. The same instance is kept when already normal, so an
    /// unchanged settings record still compares equal (records compare lists by reference).</summary>
    private static IReadOnlyList<int> NormalizePresets(IReadOnlyList<int>? presets)
    {
        var clean = (presets ?? []).Where(m => m is >= 1 and <= 1440).Distinct().Order().Take(6).ToArray();
        if (clean.Length == 0)
        {
            return TimerSettings.DefaultPresets;
        }

        return clean.SequenceEqual(TimerSettings.DefaultPresets) ? TimerSettings.DefaultPresets : presets!.SequenceEqual(clean) ? presets! : clean;
    }
}
