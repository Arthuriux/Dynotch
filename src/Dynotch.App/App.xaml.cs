using Dynotch.App.Island;
using Dynotch.App.Platform;
using Dynotch.App.Platform.Media;
using Dynotch.App.Platform.Notifications;
using Dynotch.App.Platform.Clipboard;
using Dynotch.App.Platform.Recording;
using Dynotch.App.Recording;
using Dynotch.App.ScreenSearch;
using Dynotch.App.Platform.ScreenSearch;
using Dynotch.Core.ScreenSearch;
using Dynotch.Core.Music;
using Dynotch.App.Music;
using Dynotch.App.Platform.Music;
using Dynotch.App.Transfer;
using Dynotch.App.Platform.Browser;
using Dynotch.Core.Browser;
using Dynotch.Core.Discord;
using Dynotch.Core.Timers;
using Dynotch.App.Timers;
using Dynotch.Infrastructure.Discord;
using Dynotch.Core.Transfer;
using Dynotch.Infrastructure.Transfer;
using Dynotch.Core.Recording;
using Dynotch.Core.Clipboard;
using Dynotch.Core.FileTray;
using Dynotch.Core.Widgets;
using Dynotch.Core.Themes;
using Dynotch.Core.Notifications;
using Dynotch.Core.Abstractions;
using Dynotch.Core.Lyrics;
using Dynotch.Core.Media;
using Dynotch.Core.Modules;
using Dynotch.App.Settings;
using Dynotch.Core.Displays;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Dynotch.Infrastructure;
using Dynotch.Infrastructure.Logging;
using Dynotch.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace Dynotch.App;

/// <summary>Composition root and application lifecycle.</summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = Dynotch.Core.Installation.ProductInfo.SingleInstanceMutex;

    private enum TrayCommand : uint
    {
        Show = 1, Hide, Settings, Pause, Resume, Recording, ScreenSearch, Transfer, Exit, RecordingsLibrary, IdentifySong,
    }

    private static ILogger? s_log;
    private Mutex? _singleInstance;
    private EventWaitHandle? _exitRequest;
    private RegisteredWaitHandle? _exitWait;
    private EventWaitHandle? _activateRequest;
    private RegisteredWaitHandle? _activateWait;
    private ServiceProvider? _services;
    private IslandWindow? _island;
    private TrayIcon? _tray;
    private SettingsWindow? _settingsWindow;
    private SongsWindow? _songsWindow;
    private TransferWindow? _transferWindow;
    private bool _shuttingDown;
    private Microsoft.UI.Dispatching.DispatcherQueue? _dispatcherQueue;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            s_log?.LogCritical(e.ExceptionObject as Exception, "Fatal unhandled exception.");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            s_log?.LogError(e.Exception, "Unobserved task exception.");
            e.SetObserved();
        };
    }

    public static new App Current => (App)Application.Current;

    /// <summary>Service provider (available after launch).</summary>
    public static IServiceProvider Services => Current._services ?? throw new InvalidOperationException("App not started.");

    /// <summary>Version of this build (InformationalVersion without the "+commit" part).</summary>
    internal static string RunningVersion
    {
        get
        {
            var version = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(App).Assembly)?.InformationalVersion
                          ?? typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            var plus = version.IndexOf('+');
            return plus > 0 ? version[..plus] : version;
        }
    }

    internal static void LogUnexpected(Exception ex, string context) => s_log?.LogError(ex, "Unexpected error in {Context}.", context);

    internal static void LogWarning(string message) => s_log?.LogWarning("{Message}", message);

    internal static void LogTrace(string message) => s_log?.LogTrace("{Message}", message);

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        _singleInstance = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            // Another instance is already running: opening Dynotch again (Start menu, shortcut) opens its island.
            // A sign-in launch only exits; the running copy is already where it should be.
            if (!Environment.GetCommandLineArgs().Contains(Dynotch.Core.Installation.ProductInfo.StartupArgument, StringComparer.OrdinalIgnoreCase))
            {
                SignalRunningInstance();
            }

            Exit();
            return;
        }

        try
        {
            _dispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            ListenForExitRequest();
            ListenForActivateRequest();
            _services = ConfigureServices();
            s_log = _services.GetRequiredService<ILogger<App>>();
            s_log.LogInformation("Dynotch {Version} starting on {OS}.", typeof(App).Assembly.GetName().Version, Environment.OSVersion);

            var settings = _services.GetRequiredService<SettingsService>();
            await settings.LoadAsync();
            Loc.ApplyLanguage(settings.Current.General.Language);
            await _services.GetRequiredService<WidgetLayoutService>().LoadAsync();
            await _services.GetRequiredService<ThemeService>().LoadAsync();

            _island = new IslandWindow(_services);
            _island.SettingsRequested += (_, _) => ShowSettings();
            _island.ShowIsland();

            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Dynotch.ico");
            _tray = new TrayIcon(_island.Hwnd, _island.Subclass, iconPath, Loc.Get("Tray_Tooltip"));
            _tray.Invoked += (_, _) => OpenPanel();
            _tray.MenuRequested += (_, point) => ShowTrayMenu(point);
            var tray = _tray;
            // A balloon opens what raised it: the timers page, or the tasks page for a task reminder.
            var balloonOpensTasks = false;
            _services.GetRequiredService<TimerAlerts>().Notify = (title, text) =>
            {
                balloonOpensTasks = false;
                return tray.ShowBalloon(title, text);
            };
            _services.GetRequiredService<Dynotch.Core.Productivity.TasksModule>().ReminderDue += (_, task) => _dispatcherQueue?.TryEnqueue(() =>
            {
                balloonOpensTasks = true;
                tray.ShowBalloon(task.Title, Loc.Get("Tasks_Reminder"));
            });
            _tray.BalloonClicked += (_, _) => _dispatcherQueue?.TryEnqueue(() =>
            {
                if (balloonOpensTasks)
                {
                    _island?.OpenPanelPage("Notes");
                }
                else
                {
                    _island?.OpenFromShortcut(Dynotch.Core.Hotkeys.HotkeyAction.Timer);
                }
            });

            ShowFirstRunHint(settings);
            // Modules start off the UI thread: a slow or hanging system API must never freeze the island.
            _services.GetRequiredService<NotificationModule>().OpenRequested += (_, appId) => AppLauncher.TryOpen(appId);
            _services.GetRequiredService<WindowsClipboardProvider>().Attach(_island.Hwnd, _island.Subclass);
            var hotkeys = _services.GetRequiredService<HotkeyService>();
            var recording = _services.GetRequiredService<RecordingController>();
            hotkeys.Pressed += (_, action) =>
            {
                if (action == Dynotch.Core.Hotkeys.HotkeyAction.Recording)
                {
                    recording.Toggle();
                }
                else if (action == Dynotch.Core.Hotkeys.HotkeyAction.ScreenSearch)
                {
                    _ = _services.GetRequiredService<ScreenSearchController>().StartAsync();
                }
                else
                {
                    _island?.OpenFromShortcut(action);
                }
            };
            hotkeys.Attach(_island.Hwnd, _island.Subclass);
            _services.GetRequiredService<PhoneTransferModule>().FileReceived += (_, path) =>
                _services.GetRequiredService<FileTrayModule>().AddPaths([path]);
            _services.GetRequiredService<ClipboardModule>().OpenRequested += (_, entry) => _dispatcherQueue?.TryEnqueue(() => ContentOpener.Open(entry));
            _services.GetRequiredService<NativeHostRegistration>().RefreshIfRegistered();
            var modules = _services.GetRequiredService<ModuleHost>();
            _ = Task.Run(() => modules.StartAllAsync());
            // --settings or --settings:<Section> opens the settings window at launch (handy for development).
            var settingsArg = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--settings", StringComparison.OrdinalIgnoreCase));
            if (settingsArg is not null)
            {
                ShowSettings(settingsArg.Contains(':') ? settingsArg[(settingsArg.IndexOf(':') + 1)..] : null);
            }

            // --panel:<Page> opens the panel on a page (development: check a page without clicking).
            var panelArg = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--panel:", StringComparison.OrdinalIgnoreCase));
            if (panelArg is not null)
            {
                _island.OpenPanelPage(panelArg["--panel:".Length..]);
            }

            try
            {
                Services.GetRequiredService<StartupRegistration>().MigrateLegacy();
            }
            catch (Exception ex)
            {
                s_log.LogWarning(ex, "Moving \"start with Windows\" to the Startup folder failed.");
            }

            s_log.LogInformation("Startup complete.");
        }
        catch (Exception ex)
        {
            s_log?.LogCritical(ex, "Startup failed.");
            await ShutdownAsync();
        }
    }

    private static ServiceProvider ConfigureServices()
    {
        var paths = new AppPaths();
        paths.EnsureCreated();

        // Started from its shortcut, the app's working folder is the install folder, and every program it opens
        // (links, files, the update installer) inherits it: a browser left running would keep the folder from being
        // replaced by an update. Nothing here reads relative paths.
        try
        {
            Environment.CurrentDirectory = paths.Root;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var services = new ServiceCollection();
        services.AddSingleton(paths);
        services.AddSingleton(TimeProvider.System);
        services.AddLogging(builder =>
        {
#if DEBUG
            // DYNOTCH_TRACE=1 enables very verbose input/region tracing in debug builds.
            var level = Environment.GetEnvironmentVariable("DYNOTCH_TRACE") == "1" ? LogLevel.Trace : LogLevel.Debug;
            builder.SetMinimumLevel(level);
            builder.AddProvider(new FileLoggerProvider(paths.Logs, level));
#else
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddProvider(new FileLoggerProvider(paths.Logs, LogLevel.Information));
#endif
        });

        services.AddSingleton(sp => new SqliteDatabase(paths.Database, sp.GetService<ILogger<SqliteDatabase>>()));
        services.AddSingleton<ISettingsStore, SqliteSettingsStore>();
        services.AddSingleton(sp => new SettingsService(
            sp.GetRequiredService<ISettingsStore>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<SettingsService>>()));

        services.AddSingleton(sp => new IslandStateMachine(sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new IslandInteractionController(
            sp.GetRequiredService<SettingsService>().Current.Interaction.ToOptions(),
            sp.GetRequiredService<TimeProvider>()));

        // Feature modules (each isolated by ModuleHost: a failing module never takes the app down).
        services.AddSingleton<IMediaProvider, WindowsMediaProvider>();
        services.AddSingleton(sp => new MediaModule(
            sp.GetRequiredService<IMediaProvider>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<MediaModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<MediaModule>());

        // ConfigureServices runs on the UI thread: capture its dispatcher for APIs that need it.
        services.AddSingleton(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
        services.AddSingleton<INotificationProvider, WindowsNotificationProvider>();
        services.AddSingleton(sp => new NotificationModule(
            sp.GetRequiredService<INotificationProvider>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetService<ILogger<NotificationModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<NotificationModule>());

        services.AddSingleton<WindowsClipboardProvider>();
        services.AddSingleton<IClipboardProvider>(sp => sp.GetRequiredService<WindowsClipboardProvider>());
        services.AddSingleton<IClipboardStore>(sp => new SqliteClipboardStore(sp.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton<IClipboardImageStore>(_ => new FileClipboardImageStore(paths.ClipboardImages));
        services.AddSingleton(sp => new ClipboardModule(
            sp.GetRequiredService<IClipboardProvider>(),
            sp.GetRequiredService<IClipboardStore>(),
            sp.GetRequiredService<IClipboardImageStore>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<ClipboardModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<ClipboardModule>());

        services.AddSingleton<IFileProbe, DiskFileProbe>();
        services.AddSingleton<IFileTrayStore>(sp => new SqliteFileTrayStore(sp.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton(sp => new FileTrayModule(
            sp.GetRequiredService<IFileTrayStore>(),
            sp.GetRequiredService<IFileProbe>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<FileTrayModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<FileTrayModule>());

        services.AddSingleton<IThemeStore>(sp => new SqliteThemeStore(sp.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton(sp => new ThemeService(
            sp.GetRequiredService<IThemeStore>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetService<ILogger<ThemeService>>()));

        services.AddSingleton<ISystemMonitor, Dynotch.App.Platform.SystemMonitor.WindowsSystemMonitor>();
        services.AddSingleton<ILatencyProbe, Dynotch.App.Platform.SystemMonitor.PingLatencyProbe>();
        services.AddSingleton(sp => new Dynotch.Core.SystemMonitor.SystemMonitorService(
            sp.GetRequiredService<ISystemMonitor>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<ILatencyProbe>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<Dynotch.Core.SystemMonitor.SystemMonitorService>>()));

        services.AddSingleton(_ => WidgetRegistry.CreateDefault());
        services.AddSingleton<IWidgetLayoutStore>(sp => new SqliteWidgetLayoutStore(sp.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton(sp => new WidgetLayoutService(
            sp.GetRequiredService<IWidgetLayoutStore>(),
            sp.GetRequiredService<WidgetRegistry>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<WidgetLayoutService>>()));
        services.AddSingleton(sp => new ModuleHost(sp.GetServices<IIslandModule>(), sp.GetService<ILogger<ModuleHost>>()));

        // Screen recording (spec §14).
        services.AddSingleton<IRecordingFileSystem, RecordingFileSystem>();
        services.AddSingleton<IRecordingStore>(sp => new SqliteRecordingStore(sp.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton(sp => new RecordingLibrary(sp.GetRequiredService<IRecordingStore>(), sp.GetRequiredService<IRecordingFileSystem>()));
        services.AddSingleton<IScreenCaptureProvider>(sp => new ScreenRecorder(sp.GetRequiredService<ILogger<ScreenRecorder>>()));
        services.AddSingleton(sp => new RecordingModule(
            sp.GetRequiredService<IScreenCaptureProvider>(),
            sp.GetRequiredService<RecordingLibrary>(),
            sp.GetRequiredService<IRecordingFileSystem>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            DefaultRecordingFolder(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<RecordingModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<RecordingModule>());
        services.AddSingleton(sp => new RecordingController(
            sp.GetRequiredService<RecordingModule>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<Win32DisplayService>(),
            sp.GetRequiredService<Microsoft.UI.Dispatching.DispatcherQueue>(),
            sp.GetRequiredService<ILogger<RecordingController>>()));

        // Screen search (spec §15): local OCR + QR.
        services.AddSingleton<IOcrProvider, WindowsOcrProvider>();
        services.AddSingleton<IQrDecoder, ZxingQrDecoder>();
        services.AddSingleton(sp => new ScreenSearchAnalyzer(
            sp.GetRequiredService<IOcrProvider>(),
            sp.GetRequiredService<IQrDecoder>(),
            sp.GetService<ILogger<ScreenSearchAnalyzer>>()));
        services.AddSingleton(sp => new ScreenSearchController(
            sp.GetRequiredService<ScreenSearchAnalyzer>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<Win32DisplayService>(),
            sp.GetRequiredService<RecordingController>(),
            sp.GetRequiredService<ILogger<ScreenSearchController>>()));

        // Song recognition (spec §10): offline media-session fallback + opt-in online provider.
        services.AddSingleton<ISecretStore>(_ => new DpapiSecretStore(Path.Combine(paths.Root, "secrets")));
        services.AddSingleton(_ => new HttpClient());
        if (Dynotch.Core.Installation.ProductInfo.SongRecognition)
        {
            services.AddSingleton<IMusicRecognitionProvider>(sp => new AudDProvider(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<ISecretStore>(), sp.GetRequiredService<TimeProvider>()));
        }

        services.AddSingleton<ILoopbackSampler, LoopbackSampler>();
        services.AddSingleton<ISongHistoryStore>(sp => new SqliteSongHistoryStore(sp.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton(sp => new SongRecognitionModule(
            sp.GetServices<IMusicRecognitionProvider>(),
            sp.GetRequiredService<ILoopbackSampler>(),
            sp.GetRequiredService<ISongHistoryStore>(),
            () => sp.GetRequiredService<MediaModule>().Current,
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<SongRecognitionModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<SongRecognitionModule>());

        // Synced lyrics (spec §9): local .lrc files, then LRCLIB when the user turned it on.
        services.AddSingleton<ILyricsProvider>(sp => new LocalLrcProvider(() =>
        {
            var folder = sp.GetRequiredService<SettingsService>().Current.Lyrics.LocalFolder;
            return string.IsNullOrEmpty(folder) ? LocalLrcProvider.DefaultFolder : folder;
        }));
        services.AddSingleton<ILyricsProvider>(sp => new LrclibProvider(sp.GetRequiredService<HttpClient>()));
        services.AddSingleton(sp => new LyricsModule(
            sp.GetRequiredService<IMediaProvider>(),
            sp.GetServices<ILyricsProvider>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetService<ILogger<LyricsModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<LyricsModule>());

        // Phone ↔ PC transfers on the local network (spec §32).
        services.AddSingleton<IPhoneTransferProvider>(sp => new LocalTransferServer(sp.GetService<ILogger<LocalTransferServer>>()) { Text = TransferTexts() });
        services.AddSingleton(sp => new PhoneTransferModule(
            sp.GetRequiredService<IPhoneTransferProvider>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Dynotch"),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<PhoneTransferModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<PhoneTransferModule>());

        // Opt-in update check (spec §43): latest GitHub release, installer verified by SHA-256.
        services.AddSingleton(sp => new Dynotch.Core.Updates.UpdateModule(
            sp.GetRequiredService<HttpClient>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<IslandStateMachine>(),
            Dynotch.Core.Updates.ReleaseParser.ParseVersion(RunningVersion) ?? new Version(0, 0, 0),
            Path.Combine(paths.Root, "updates"),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<Dynotch.Core.Updates.UpdateModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<Dynotch.Core.Updates.UpdateModule>());

        // Browser downloads (spec §31): extension → native host → per-user pipe.
        services.AddSingleton<IBrowserIntegration>(sp => new PipeBrowserChannel(sp.GetRequiredService<ILogger<PipeBrowserChannel>>()));
        services.AddSingleton(sp => new BrowserDownloadsModule(
            sp.GetRequiredService<IBrowserIntegration>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetService<ILogger<BrowserDownloadsModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<BrowserDownloadsModule>());
        services.AddSingleton(_ => new NativeHostRegistration(paths.Root));

        // Discord voice controls (spec §33): optional, isolated module over Discord's local RPC.
        services.AddSingleton<IDiscordTransport, PipeDiscordTransport>();
        services.AddSingleton(sp => new DiscordModule(
            sp.GetRequiredService<IDiscordTransport>(),
            sp.GetRequiredService<HttpClient>(),
            sp.GetRequiredService<ISecretStore>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<DiscordModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<DiscordModule>());

        // Timers, alarms and Pomodoro (spec §27).
        services.AddSingleton<ITimerStore>(sp => new SqliteTimerStore(sp.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton(sp => new TimersModule(
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<ITimerStore>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<TimersModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<TimersModule>());
        // Control center: audio output, quick toggles and system actions (spec §18, §19, §30).
        services.AddSingleton<IAudioProvider>(sp => new Dynotch.App.Platform.Audio.CoreAudioProvider(
            sp.GetRequiredService<ILogger<Dynotch.App.Platform.Audio.CoreAudioProvider>>()));
        services.AddSingleton<Dynotch.Core.ControlCenter.ISystemControls>(sp => new Dynotch.App.Platform.Audio.WindowsSystemControls(
            sp.GetRequiredService<ILogger<Dynotch.App.Platform.Audio.WindowsSystemControls>>()));
        services.AddSingleton(sp => new Dynotch.Core.ControlCenter.ControlCenterModule(
            sp.GetRequiredService<IAudioProvider>(),
            sp.GetRequiredService<Dynotch.Core.ControlCenter.ISystemControls>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<Dynotch.Core.ControlCenter.ControlCenterModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<Dynotch.Core.ControlCenter.ControlCenterModule>());
        // Privacy indicators: microphone / camera in use (spec §16).
        services.AddSingleton<Dynotch.Core.Privacy.IPrivacyUsageProvider>(sp => new Dynotch.App.Platform.Privacy.ConsentStorePrivacyProvider(
            sp.GetRequiredService<ILogger<Dynotch.App.Platform.Privacy.ConsentStorePrivacyProvider>>()));
        services.AddSingleton(sp => new Dynotch.Core.Privacy.PrivacyModule(
            sp.GetRequiredService<Dynotch.Core.Privacy.IPrivacyUsageProvider>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            Environment.ProcessPath,
            sp.GetService<ILogger<Dynotch.Core.Privacy.PrivacyModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<Dynotch.Core.Privacy.PrivacyModule>());
        services.AddSingleton<IBluetoothProvider>(sp => new Dynotch.App.Platform.Bluetooth.WindowsBluetoothProvider(
            sp.GetRequiredService<ILogger<Dynotch.App.Platform.Bluetooth.WindowsBluetoothProvider>>()));
        services.AddSingleton(sp => new Dynotch.Core.Bluetooth.BluetoothModule(
            sp.GetRequiredService<IBluetoothProvider>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<ILogger<Dynotch.Core.Bluetooth.BluetoothModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<Dynotch.Core.Bluetooth.BluetoothModule>());
        // Tasks, notes and quick launch (spec §25, §26, §29).
        services.AddSingleton<Dynotch.Core.Productivity.ITaskStore>(sp => new SqliteTaskStore(sp.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton<Dynotch.Core.Productivity.INoteStore>(sp => new SqliteNoteStore(sp.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton<Dynotch.Core.Productivity.IQuickLaunchStore>(sp => new SqliteQuickLaunchStore(sp.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton<Dynotch.Core.Productivity.IQuickLauncher>(sp => new Dynotch.App.Platform.QuickLaunch.ShellQuickLauncher(
            sp.GetRequiredService<ILogger<Dynotch.App.Platform.QuickLaunch.ShellQuickLauncher>>()));
        services.AddSingleton(sp => new Dynotch.Core.Productivity.TasksModule(
            sp.GetRequiredService<Dynotch.Core.Productivity.ITaskStore>(),
            sp.GetRequiredService<IslandStateMachine>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<Dynotch.Core.Productivity.TasksModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<Dynotch.Core.Productivity.TasksModule>());
        services.AddSingleton(sp => new Dynotch.Core.Productivity.NotesModule(
            sp.GetRequiredService<Dynotch.Core.Productivity.INoteStore>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<Dynotch.Core.Productivity.NotesModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<Dynotch.Core.Productivity.NotesModule>());
        services.AddSingleton(sp => new Dynotch.Core.Productivity.QuickLaunchModule(
            sp.GetRequiredService<Dynotch.Core.Productivity.IQuickLaunchStore>(),
            sp.GetRequiredService<Dynotch.Core.Productivity.IQuickLauncher>(),
            sp.GetService<ILogger<Dynotch.Core.Productivity.QuickLaunchModule>>()));
        services.AddSingleton<IIslandModule>(sp => sp.GetRequiredService<Dynotch.Core.Productivity.QuickLaunchModule>());
        services.AddSingleton(sp => new TimerAlerts(
            sp.GetRequiredService<TimersModule>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetService<ILogger<TimerAlerts>>()));

        services.AddSingleton<HotkeyService>();
        services.AddSingleton(sp => new DiagnosticsExporter(sp.GetRequiredService<AppPaths>()));
        services.AddSingleton<Win32DisplayService>();
        services.AddSingleton<IDisplayService>(sp => sp.GetRequiredService<Win32DisplayService>());
        services.AddSingleton<StartupRegistration>();
        return services.BuildServiceProvider();
    }

    /// <summary>Videos\Dynotch (falls back to the profile folder when the Videos known folder is unavailable).</summary>
    private static string DefaultRecordingFolder()
    {
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrEmpty(videos))
        {
            videos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos");
        }

        return Path.Combine(videos, "Dynotch");
    }

    private void ShowFirstRunHint(SettingsService settings)
    {
        if (settings.Current.General.FirstRunCompleted)
        {
            return;
        }

        Services.GetRequiredService<IslandStateMachine>().Post(new IslandActivity
        {
            Id = "dynotch.first-run",
            Kind = IslandActivityKind.SystemEvent,
            Priority = IslandPriority.Low,
            Duration = TimeSpan.FromSeconds(10),
            RequestsPeek = true,
            Glyph = "",
            Title = Loc.Get("App_Name"),
            Subtitle = Loc.Get("Island_FirstRunHint"),
        });
        settings.Update(s => s with { General = s.General with { FirstRunCompleted = true, WelcomePending = true } });
    }

    // ---------------------------------------------------------------- tray

    private void ShowTrayMenu(Native.POINT point)
    {
        if (_tray is null)
        {
            return;
        }

        var interaction = Services.GetRequiredService<IslandInteractionController>();
        var recordingModule = Services.GetRequiredService<RecordingModule>();

        var items = new List<TrayMenuItem>
        {
            new((uint)TrayCommand.Show, Loc.Get("Tray_Show"), Enabled: interaction.IsUserHidden),
            new((uint)TrayCommand.Hide, Loc.Get("Tray_Hide"), Enabled: !interaction.IsUserHidden),
            new((uint)TrayCommand.Settings, Loc.Get("Tray_Settings")),
            TrayMenuItem.Separator,
            interaction.IsPaused
                ? new((uint)TrayCommand.Resume, Loc.Get("Tray_Resume"))
                : new((uint)TrayCommand.Pause, Loc.Get("Tray_Pause")),
            TrayMenuItem.Separator,
            recordingModule.State is RecordingState.Recording or RecordingState.Paused
                ? new((uint)TrayCommand.Recording, Loc.Get("Tray_StopRecording"))
                : new((uint)TrayCommand.Recording, Loc.Get("Tray_StartRecording"), Enabled: recordingModule.State == RecordingState.Idle),
            new((uint)TrayCommand.RecordingsLibrary, Loc.Get("Rec_LibraryTitle")),
            new((uint)TrayCommand.ScreenSearch, Loc.Get("Tray_ScreenSearch")),
            new((uint)TrayCommand.Transfer, Loc.Get("Tray_Transfer")),
            TrayMenuItem.Separator,
            new((uint)TrayCommand.Exit, Loc.Get("Tray_Exit")),
        };
        if (Dynotch.Core.Installation.ProductInfo.SongRecognition)
        {
            items.Insert(items.FindIndex(i => i.Id == (uint)TrayCommand.Transfer), new((uint)TrayCommand.IdentifySong, Loc.Get("Music_Identify")));
        }

        switch ((TrayCommand)_tray.ShowMenu(items, point))
        {
            case TrayCommand.Show:
                interaction.SetUserHidden(false);
                break;
            case TrayCommand.Hide:
                interaction.SetUserHidden(true);
                break;
            case TrayCommand.Settings:
                ShowSettings();
                break;
            case TrayCommand.Pause:
                interaction.SetPaused(true);
                _island?.RefreshContent();
                break;
            case TrayCommand.Resume:
                interaction.SetPaused(false);
                _island?.RefreshContent();
                break;
            case TrayCommand.Recording:
                Services.GetRequiredService<RecordingController>().Toggle();
                break;
            case TrayCommand.Transfer:
                ShowTransfer();
                break;
            case TrayCommand.IdentifySong:
                _ = Services.GetRequiredService<SongRecognitionModule>().IdentifyAsync();
                break;
            case TrayCommand.ScreenSearch:
                _ = Services.GetRequiredService<ScreenSearchController>().StartAsync();
                break;
            case TrayCommand.RecordingsLibrary:
                Services.GetRequiredService<RecordingController>().ShowLibrary();
                break;
            case TrayCommand.Exit:
                _ = ShutdownAsync();
                break;
        }
    }

    private void OpenPanel()
    {
        Services.GetRequiredService<IslandInteractionController>().OpenPanel();
    }

    internal void ShowSettings(string? section = null)
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(section);
            _settingsWindow.Hidden += (_, _) => MemoryTrim.Schedule();
            var settingsHwnd = WinRT.Interop.WindowNative.GetWindowHandle(_settingsWindow);
            var recording = Services.GetRequiredService<RecordingController>();
            recording.ExcludeFromCapture(settingsHwnd);
            _settingsWindow.Closed += (_, _) =>
            {
                recording.ForgetWindow(settingsHwnd);
                _settingsWindow = null;
            };
        }
        else
        {
            _settingsWindow.Present(section);
        }

        _settingsWindow.Activate();
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_settingsWindow);
        if (!WindowActivation.BringToFront(hwnd))
        {
            s_log?.LogWarning("Settings window could not be brought to the foreground.");
        }
    }

    /// <summary>Opens (or shows) the phone transfer session window.</summary>
    internal async void ShowTransfer()
    {
        try
        {
            if (_transferWindow is not null)
            {
                _transferWindow.Activate();
                WindowActivation.BringToFront(WinRT.Interop.WindowNative.GetWindowHandle(_transferWindow));
                return;
            }

            var module = Services.GetRequiredService<PhoneTransferModule>();
            var session = await module.OpenSessionAsync();
            _transferWindow = new TransferWindow(module, session);
            MemoryTrim.AfterClose(_transferWindow);
            _transferWindow.Closed += (_, _) => _transferWindow = null;
            _transferWindow.Activate();
            WindowActivation.BringToFront(WinRT.Interop.WindowNative.GetWindowHandle(_transferWindow));
        }
        catch (Exception ex)
        {
            s_log?.LogWarning(ex, "Transfer session could not start.");
            Services.GetRequiredService<IslandStateMachine>().Post(new IslandActivity
            {
                Id = PhoneTransferModule.ActivityId,
                Kind = IslandActivityKind.FileDrop,
                Priority = IslandPriority.High,
                Duration = TimeSpan.FromSeconds(6),
                RequestsPeek = true,
                Glyph = "",
                Title = Loc.Get("Transfer_ErrorTitle"),
                Subtitle = Loc.Get("Transfer_ErrorNoNetwork"),
            });
        }
    }

    private static TransferPageText TransferTexts() => new(
        "Dynotch", Loc.Get("Transfer_PageSend"), Loc.Get("Transfer_PageChoose"), Loc.Get("Transfer_PageWaiting"), Loc.Get("Transfer_PageSending"),
        Loc.Get("Transfer_PageSent"), Loc.Get("Transfer_PageRejected"), Loc.Get("Transfer_PageTooLarge"), Loc.Get("Transfer_PageFailed"),
        Loc.Get("Transfer_PageFromPc"), Loc.Get("Transfer_PageNoFiles"), Loc.Get("Transfer_PageDownload"), Loc.Get("Transfer_PageCodePrompt"),
        Loc.Get("Transfer_PageCodeButton"), Loc.Get("Transfer_PageCodeWrong"), Loc.Get("Transfer_PageCodeLocked"), Loc.Get("Transfer_PageExpired"),
        Loc.Get("Transfer_PageMaxSize"));

    /// <summary>Identified songs and their history.</summary>
    internal void ShowSongs()
    {
        if (_songsWindow is null)
        {
            _songsWindow = new SongsWindow(Services.GetRequiredService<SongRecognitionModule>());
            MemoryTrim.AfterClose(_songsWindow);
            _songsWindow.Closed += (_, _) => _songsWindow = null;
        }

        _songsWindow.Activate();
        WindowActivation.BringToFront(WinRT.Interop.WindowNative.GetWindowHandle(_songsWindow));
    }

    // ---------------------------------------------------------------- shutdown & faults

    /// <summary>
    /// The installer (spec §56) signals a per-user named event to close Dynotch cleanly before replacing its files or
    /// uninstalling, instead of killing it mid-write.
    /// </summary>
    private void ListenForExitRequest()
    {
        try
        {
            _exitRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Dynotch.Core.Installation.ProductInfo.ExitEvent);
            _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitRequest, (_, _) =>
                _dispatcherQueue?.TryEnqueue(() => _ = ShutdownAsync()), null, Timeout.Infinite, executeOnlyOnce: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            s_log?.LogWarning(ex, "Exit request event unavailable.");
        }
    }

    private static void SignalRunningInstance()
    {
        try
        {
            using var activate = EventWaitHandle.OpenExisting(Dynotch.Core.Installation.ProductInfo.ActivateEvent);
            activate.Set();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            // The running instance is older or still starting: nothing to open.
        }
    }

    /// <summary>A second launch signals this event; the island panel opens as if the tray icon had been clicked.</summary>
    private void ListenForActivateRequest()
    {
        try
        {
            _activateRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Dynotch.Core.Installation.ProductInfo.ActivateEvent);
            _activateWait = ThreadPool.RegisterWaitForSingleObject(_activateRequest, (_, _) =>
                _dispatcherQueue?.TryEnqueue(() =>
                {
                    if (_island is not null && !_shuttingDown)
                    {
                        s_log?.LogInformation("Activated by a second launch.");
                        OpenPanel();
                    }
                }), null, Timeout.Infinite, executeOnlyOnce: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            s_log?.LogWarning(ex, "Activate request event unavailable.");
        }
    }

    internal async Task ShutdownAsync()
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;
        s_log?.LogInformation("Shutting down.");
        try
        {
            _tray?.Dispose();
            if (_settingsWindow is not null)
            {
                _settingsWindow.AllowClose = true;
                _settingsWindow.Close();
            }
            _island?.Shutdown();
            if (_services is not null)
            {
                await _services.GetRequiredService<ModuleHost>().StopAllAsync();
                await _services.GetRequiredService<SettingsService>().DisposeAsync();
                await _services.GetRequiredService<WidgetLayoutService>().DisposeAsync();
                _services.GetRequiredService<IslandStateMachine>().Dispose();
                _services.GetRequiredService<IslandInteractionController>().Dispose();
                await _services.DisposeAsync(); // flushes the file logger
            }
        }
        catch (Exception ex)
        {
            s_log?.LogError(ex, "Error during shutdown.");
        }
        finally
        {
            _exitWait?.Unregister(null);
            _exitRequest?.Dispose();
            _activateWait?.Unregister(null);
            _activateRequest?.Dispose();
            _singleInstance?.ReleaseMutex();
            _singleInstance?.Dispose();
            Exit();
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // Spec §50: one failing component must not take the whole app down.
        s_log?.LogError(e.Exception, "Unhandled UI exception (recovered).");
        e.Handled = true;
    }
}
