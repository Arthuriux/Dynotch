using Dynotch.Core.Islands;
using Dynotch.Core.Recording;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Recording;

internal sealed class FakeFiles : IRecordingFileSystem
{
    public HashSet<string> Existing { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Recycled { get; } = [];
    public List<string> Folders { get; } = [];
    public long? Free { get; set; } = 10L * 1024 * 1024 * 1024;
    public bool FolderFails { get; set; }

    public bool FileExists(string path) => Existing.Contains(path);

    public void EnsureFolder(string folder)
    {
        if (FolderFails)
        {
            throw new UnauthorizedAccessException();
        }

        Folders.Add(folder);
    }

    public long? FreeSpace(string folder) => Free;

    public long SizeOf(string path) => Existing.Contains(path) ? 4096 : throw new FileNotFoundException();

    public void Recycle(string path)
    {
        Existing.Remove(path);
        Recycled.Add(path);
    }

    public void Move(string from, string to)
    {
        Existing.Remove(from);
        Existing.Add(to);
    }
}

internal sealed class MemoryRecordingStore : IRecordingStore
{
    public Dictionary<string, RecordingEntry> Rows { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<IReadOnlyList<RecordingEntry>> LoadAsync(CancellationToken c = default) =>
        Task.FromResult<IReadOnlyList<RecordingEntry>>(Rows.Values.ToList());

    public Task UpsertAsync(RecordingEntry entry, CancellationToken c = default)
    {
        Rows[entry.Path] = entry;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string path, CancellationToken c = default)
    {
        Rows.Remove(path);
        return Task.CompletedTask;
    }
}

internal sealed class FakeRecorder(FakeFiles files) : IScreenCaptureProvider
{
    public bool FailStart { get; set; }
    public bool Running { get; private set; }
    public bool Paused { get; private set; }
    public RecordingOptions? Options { get; private set; }
    public double MicrophoneLevel => 0.5;
    public bool HasMicrophone => Options?.Audio is CaptureAudio.Microphone or CaptureAudio.Both;
    public IReadOnlyList<string> Warnings => [];

    public event EventHandler<string>? Interrupted;

    public Task StartAsync(CaptureSource source, RecordingOptions options, CancellationToken cancellationToken = default)
    {
        if (FailStart)
        {
            throw new InvalidOperationException("no encoder");
        }

        Options = options;
        Running = true;
        return Task.CompletedTask;
    }

    public void Pause() => Paused = true;

    public void Resume() => Paused = false;

    public Task<RecordingResult> StopAsync()
    {
        Running = false;
        files.Existing.Add(Options!.OutputPath);
        return Task.FromResult(new RecordingResult(Options.OutputPath, TimeSpan.FromSeconds(42), 1920, 1080));
    }

    public void Interrupt() => Interrupted?.Invoke(this, "window closed");
}

public class RecordingFilesTests
{
    [Fact]
    public void Default_name_is_sortable_and_file_safe()
    {
        var name = RecordingFiles.DefaultBaseName(new DateTimeOffset(2026, 11, 30, 14, 5, 22, TimeSpan.Zero));
        Assert.Equal("Dynotch 2026-11-30 14.05.22", name);
        Assert.True(name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    [Fact]
    public void Unique_path_appends_a_counter()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\v\a.mp4", @"C:\v\a (2).mp4" };
        Assert.Equal(@"C:\v\a (3).mp4", RecordingFiles.UniquePath(@"C:\v", "a", taken.Contains));
        Assert.Equal(@"C:\v\b.mp4", RecordingFiles.UniquePath(@"C:\v", "b", taken.Contains));
    }

    [Theory]
    [InlineData("  Demo final  ", "Demo final")]
    [InlineData("demo.mp4", "demo")]
    [InlineData("demo. ", "demo")]
    [InlineData("a:b", null)]
    [InlineData("con", null)]
    [InlineData("CON.backup", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("x/y", null)]
    public void Clean_name(string input, string? expected) => Assert.Equal(expected, RecordingFiles.CleanName(input));

    [Fact]
    public void Clean_name_rejects_very_long_names() => Assert.Null(RecordingFiles.CleanName(new string('a', 201)));

    [Fact]
    public void Sizes_are_even_and_fit_4k()
    {
        Assert.Equal((1920, 1080), RecordingFiles.EvenSize(1921, 1081));
        Assert.Equal((2, 2), RecordingFiles.EvenSize(1, 0));
        Assert.Equal((3840, 2160), RecordingFiles.OutputSize(3840, 2160));
        Assert.Equal((2560, 1440), RecordingFiles.OutputSize(2560, 1440));
        var (w, h) = RecordingFiles.OutputSize(5120, 1440); // super-ultrawide: scaled to 3840 wide
        Assert.Equal(3840, w);
        Assert.Equal(1080, h);
        var (pw, ph) = RecordingFiles.OutputSize(2160, 3840); // portrait monitor
        Assert.True(pw <= RecordingFiles.MaxWidth && ph <= RecordingFiles.MaxHeight);
        Assert.Equal(0, pw % 2);
        Assert.Equal(0, ph % 2);
    }

    [Fact]
    public void Bitrate_grows_with_quality_and_is_clamped()
    {
        var standard = RecordingFiles.VideoBitrate(1920, 1080, 30, RecordingQuality.Standard);
        var high = RecordingFiles.VideoBitrate(1920, 1080, 30, RecordingQuality.High);
        var max = RecordingFiles.VideoBitrate(1920, 1080, 30, RecordingQuality.Maximum);
        Assert.True(standard < high && high < max);
        Assert.Equal(1_500_000u, RecordingFiles.VideoBitrate(16, 16, 30, RecordingQuality.Standard));
        Assert.Equal(80_000_000u, RecordingFiles.VideoBitrate(3840, 2160, 60, RecordingQuality.Maximum));
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(30, 30)]
    [InlineData(44, 30)]
    [InlineData(60, 60)]
    [InlineData(240, 60)]
    public void Frame_rate_is_30_or_60(int input, int expected) => Assert.Equal(expected, RecordingFiles.NormalizeFrameRate(input));
}

public class RecordingClockTests
{
    [Fact]
    public void Pauses_do_not_count()
    {
        var time = new FakeTimeProvider();
        var clock = new RecordingClock(time);
        clock.Start();
        time.Advance(TimeSpan.FromSeconds(10));
        clock.Pause();
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(TimeSpan.FromSeconds(10), clock.Elapsed);
        clock.Start();
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(TimeSpan.FromSeconds(15), clock.Elapsed);
        Assert.True(clock.IsRunning);
        clock.Reset();
        Assert.Equal(TimeSpan.Zero, clock.Elapsed);
    }

    [Fact]
    public void Payload_counts_only_while_recording()
    {
        var at = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
        var running = new RecordingPayload(RecordingState.Recording, TimeSpan.FromSeconds(10), at, "Pantalla 1");
        Assert.Equal(TimeSpan.FromSeconds(13), running.Elapsed(at.AddSeconds(3)));
        var paused = running with { State = RecordingState.Paused };
        Assert.Equal(TimeSpan.FromSeconds(10), paused.Elapsed(at.AddSeconds(3)));
    }
}

public class RecordingLibraryTests
{
    private static RecordingEntry E(string path, int minute = 0) =>
        new(path, DateTimeOffset.UnixEpoch.AddMinutes(minute), TimeSpan.FromSeconds(5), 100, 1920, 1080);

    [Fact]
    public async Task Lists_newest_first_and_forgets_missing_files()
    {
        var files = new FakeFiles();
        var store = new MemoryRecordingStore();
        store.Rows[@"C:\v\old.mp4"] = E(@"C:\v\old.mp4", 1);
        store.Rows[@"C:\v\new.mp4"] = E(@"C:\v\new.mp4", 2);
        store.Rows[@"C:\v\gone.mp4"] = E(@"C:\v\gone.mp4", 3);
        files.Existing.UnionWith([@"C:\v\old.mp4", @"C:\v\new.mp4"]);
        var library = new RecordingLibrary(store, files);
        await library.LoadAsync();

        Assert.Equal(["new", "old"], library.Items.Select(i => i.Name));
        Assert.False(store.Rows.ContainsKey(@"C:\v\gone.mp4"));
    }

    [Fact]
    public async Task Delete_recycles_the_file()
    {
        var files = new FakeFiles();
        var store = new MemoryRecordingStore();
        var library = new RecordingLibrary(store, files);
        files.Existing.Add(@"C:\v\a.mp4");
        await library.AddAsync(E(@"C:\v\a.mp4"));
        await library.DeleteAsync(library.Items[0]);
        Assert.Equal([@"C:\v\a.mp4"], files.Recycled);
        Assert.Empty(library.Items);
        Assert.Empty(store.Rows);
    }

    [Fact]
    public async Task Rename_moves_the_file_and_rejects_conflicts()
    {
        var files = new FakeFiles();
        var store = new MemoryRecordingStore();
        var library = new RecordingLibrary(store, files);
        files.Existing.UnionWith([@"C:\v\a.mp4", @"C:\v\taken.mp4"]);
        await library.AddAsync(E(@"C:\v\a.mp4"));

        Assert.Null(await library.RenameAsync(library.Items[0], "taken"));
        Assert.Null(await library.RenameAsync(library.Items[0], "bad:name"));

        var renamed = await library.RenameAsync(library.Items[0], "Demo");
        Assert.Equal(@"C:\v\Demo.mp4", renamed!.Path);
        Assert.Contains(@"C:\v\Demo.mp4", files.Existing);
        Assert.Equal(@"C:\v\Demo.mp4", library.Items.Single().Path);
        Assert.True(store.Rows.ContainsKey(@"C:\v\Demo.mp4"));
        Assert.False(store.Rows.ContainsKey(@"C:\v\a.mp4"));

        // Changing only the case renames the same file.
        var cased = await library.RenameAsync(library.Items[0], "demo");
        Assert.Equal(@"C:\v\demo.mp4", cased!.Path);
    }
}

public class RecordingModuleTests
{
    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class Rig
    {
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        public FakeFiles Files { get; } = new();
        public MemoryRecordingStore Store { get; } = new();
        public FakeRecorder Recorder { get; }
        public IslandStateMachine States { get; }
        public SettingsService Settings { get; }
        public RecordingModule Module { get; }

        public Rig()
        {
            Recorder = new FakeRecorder(Files);
            States = new IslandStateMachine(Time);
            Settings = new SettingsService(new NullSettingsStore(), Time);
            Module = new RecordingModule(Recorder, new RecordingLibrary(Store, Files), Files, States, Settings, @"C:\Videos\Dynotch", Time);
        }
    }

    private static readonly CaptureSource Screen = new(CaptureTarget.CurrentScreen, "Pantalla 1");

    [Fact]
    public async Task Start_shows_a_critical_capsule_with_the_settings()
    {
        var r = new Rig();
        r.Settings.Update(s => s with { Recording = s.Recording with { Audio = CaptureAudio.Both, FrameRate = 60 } });
        Assert.True(await r.Module.StartRecordingAsync(Screen));

        Assert.Equal(RecordingState.Recording, r.Module.State);
        Assert.StartsWith(@"C:\Videos\Dynotch\Dynotch 2026-11-30", r.Recorder.Options!.OutputPath);
        Assert.EndsWith(".mp4", r.Recorder.Options.OutputPath);
        Assert.Equal(CaptureAudio.Both, r.Recorder.Options.Audio);
        Assert.Equal(60, r.Recorder.Options.FrameRate);
        var activity = r.States.Current!;
        Assert.Equal(IslandActivityKind.Recording, activity.Kind);
        Assert.Equal(IslandPriority.Critical, activity.Priority);
        Assert.Null(activity.Duration);
        Assert.Equal("Pantalla 1", Assert.IsType<RecordingPayload>(activity.Payload).SourceName);
        Assert.True(r.Module.IsCapturing);
        Assert.True(r.Module.HasMicrophone);
        Assert.Equal(0.5, r.Module.MicrophoneLevel);

        // A second start while recording is ignored.
        Assert.False(await r.Module.StartRecordingAsync(Screen));
    }

    [Fact]
    public async Task Pause_stops_the_clock()
    {
        var r = new Rig();
        await r.Module.StartRecordingAsync(Screen);
        r.Time.Advance(TimeSpan.FromSeconds(10));
        r.Module.TogglePause();
        Assert.True(r.Recorder.Paused);
        Assert.Equal(RecordingState.Paused, r.Module.State);
        Assert.Equal(0, r.Module.MicrophoneLevel);
        r.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(TimeSpan.FromSeconds(10), r.Module.Elapsed);
        var payload = Assert.IsType<RecordingPayload>(r.States.Current!.Payload);
        Assert.Equal(TimeSpan.FromSeconds(10), payload.Elapsed(r.Time.GetUtcNow()));

        r.Module.TogglePause();
        Assert.False(r.Recorder.Paused);
        r.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TimeSpan.FromSeconds(12), r.Module.Elapsed);
    }

    [Fact]
    public async Task Stop_saves_to_the_library_and_announces_it()
    {
        var r = new Rig();
        RecordingEntry? saved = null;
        r.Module.Saved += (_, e) => saved = e;
        await r.Module.StartRecordingAsync(Screen);
        r.Time.Advance(TimeSpan.FromSeconds(42));
        var entry = await r.Module.StopRecordingAsync();

        Assert.NotNull(entry);
        Assert.Same(entry, saved);
        Assert.Equal(RecordingState.Idle, r.Module.State);
        Assert.False(r.Module.IsCapturing);
        Assert.Equal(TimeSpan.FromSeconds(42), entry!.Duration);
        Assert.Equal(4096, entry.SizeBytes);
        Assert.Single(r.Module.Library.Items);
        Assert.True(r.Store.Rows.ContainsKey(entry.Path));
        Assert.False(r.States.IsActive(RecordingModule.ActivityId));
        var message = r.States.Current!;
        Assert.Equal(RecordingModule.MessageActivityId, message.Id);
        Assert.Equal(entry.Path, Assert.IsType<RecordingSavedPayload>(message.Payload).Path);
        Assert.Null(await r.Module.StopRecordingAsync()); // nothing to stop
    }

    [Fact]
    public async Task Failures_are_reported_and_leave_the_module_idle()
    {
        var r = new Rig();
        r.Recorder.FailStart = true;
        Assert.False(await r.Module.StartRecordingAsync(Screen));
        Assert.Equal(RecordingState.Idle, r.Module.State);
        Assert.Equal(IslandPriority.High, r.States.Current!.Priority);

        r.Recorder.FailStart = false;
        r.Files.Free = 100 * 1024 * 1024; // 100 MB left
        Assert.False(await r.Module.StartRecordingAsync(Screen));
        Assert.False(r.Recorder.Running);

        r.Files.Free = null; // unknown free space does not block
        r.Files.FolderFails = true;
        Assert.False(await r.Module.StartRecordingAsync(Screen));
        Assert.False(r.Recorder.Running);
    }

    [Fact]
    public async Task Custom_folder_is_used_and_names_never_collide()
    {
        var r = new Rig();
        r.Settings.Update(s => s with { Recording = s.Recording with { OutputFolder = @"D:\Capturas" } });
        r.Files.Existing.Add(@"D:\Capturas\Dynotch 2026-11-30 12.00.00.mp4");
        await r.Module.StartRecordingAsync(Screen);
        Assert.Equal(@"D:\Capturas\Dynotch 2026-11-30 12.00.00 (2).mp4", r.Recorder.Options!.OutputPath);
        Assert.Contains(@"D:\Capturas", r.Files.Folders);
    }

    [Fact]
    public async Task Interrupted_capture_is_saved()
    {
        var r = new Rig();
        await r.Module.StartRecordingAsync(Screen);
        r.Recorder.Interrupt();
        for (var i = 0; i < 50 && r.Module.State != RecordingState.Idle; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(RecordingState.Idle, r.Module.State);
        Assert.Single(r.Module.Library.Items);
    }

    [Fact]
    public async Task App_shutdown_finalizes_a_running_recording()
    {
        var r = new Rig();
        await r.Module.StartRecordingAsync(Screen);
        r.Module.TogglePause();
        await r.Module.StopAsync(default);
        Assert.Single(r.Module.Library.Items);
    }

    [Fact]
    public void Settings_are_normalized()
    {
        var s = SettingsNormalizer.Normalize(new AppSettings
        {
            Recording = new RecordingSettings
            {
                Target = (CaptureTarget)99,
                Audio = (CaptureAudio)(-1),
                Quality = (RecordingQuality)7,
                FrameRate = 144,
                OutputFolder = "relative\\path",
                MicrophoneId = "  ",
            },
        }).Recording;
        Assert.Equal(CaptureTarget.CurrentScreen, s.Target);
        Assert.Equal(CaptureAudio.System, s.Audio);
        Assert.Equal(RecordingQuality.High, s.Quality);
        Assert.Equal(60, s.FrameRate);
        Assert.Equal(string.Empty, s.OutputFolder);
        Assert.Equal(string.Empty, s.MicrophoneId);

        var ok = SettingsNormalizer.Normalize(new AppSettings { Recording = new RecordingSettings { OutputFolder = @"D:\Videos" } }).Recording;
        Assert.Equal(@"D:\Videos", ok.OutputFolder);
    }
}
