using Dynotch.Core.Islands;
using Dynotch.Core.Privacy;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Privacy;

public class PrivacyTests
{
    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class FakeProvider : IPrivacyUsageProvider
    {
        public List<ConsentEntry> Entries { get; } = [];
        public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool Started { get; private set; }

        public event EventHandler? Changed;

        public void Start() => Started = true;
        public void Stop() => Started = false;
        public IReadOnlyList<ConsentEntry> ReadEntries() => Entries.ToList();
        public bool IsRunningSinceStart(ConsentEntry entry) => Running.Contains(entry.KeyName);
        public string DisplayName(ConsentEntry entry) => entry.FallbackName;
        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
    }

    private static readonly long T1 = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero).ToFileTime();
    private static readonly long T2 = new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero).ToFileTime();

    private static ConsentEntry Exe(PrivacyResource r, string key, long start, long stop = 0) => new(r, key, false, start, stop);

    private static (PrivacyModule Module, FakeProvider Provider, IslandStateMachine States, SettingsService Settings) Create()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var states = new IslandStateMachine(time);
        var settings = new SettingsService(new NullSettingsStore(), time);
        var provider = new FakeProvider();
        return (new PrivacyModule(provider, states, settings, @"C:\Apps\Dynotch.exe"), provider, states, settings);
    }

    [Fact]
    public void Entry_parses_desktop_paths_and_package_names()
    {
        var exe = Exe(PrivacyResource.Microphone, @"C:#Program Files#Discord#Discord.exe", T1);
        Assert.Equal(@"C:\Program Files\Discord\Discord.exe", exe.ExePath);
        Assert.Null(exe.PackageFamilyName);
        Assert.Equal("Discord", exe.FallbackName);
        Assert.True(exe.MarkedInUse);

        var pkg = new ConsentEntry(PrivacyResource.Camera, "Microsoft.WindowsCamera_8wekyb3d8bbwe", true, T1, T2);
        Assert.Null(pkg.ExePath);
        Assert.Equal("Microsoft.WindowsCamera_8wekyb3d8bbwe", pkg.PackageFamilyName);
        Assert.Equal("WindowsCamera", pkg.FallbackName);
        Assert.False(pkg.MarkedInUse);
    }

    [Fact]
    public void Evaluator_rejects_stopped_stale_and_own_entries()
    {
        var provider = new FakeProvider();
        provider.Entries.AddRange(
        [
            Exe(PrivacyResource.Microphone, @"C:#a#Old.exe", T1, T2),     // stopped
            Exe(PrivacyResource.Camera, @"C:#a#Crashed.exe", T1),          // stale: not running
            Exe(PrivacyResource.Microphone, @"C:#Apps#Dynotch.exe", T2),  // ourselves
            Exe(PrivacyResource.Microphone, @"C:#a#Zoom.exe", T1),
            Exe(PrivacyResource.Camera, @"C:#a#Teams.exe", T2),
        ]);
        provider.Running.UnionWith([@"C:#a#Old.exe", @"C:#Apps#Dynotch.exe", @"C:#a#Zoom.exe", @"C:#a#Teams.exe"]);

        var active = PrivacyEvaluator.Active(provider.Entries, provider, @"C:\Apps\Dynotch.exe");

        Assert.Equal(["Teams", "Zoom"], active.Select(u => u.AppName)); // newest first
        Assert.Equal(PrivacyResource.Camera, active[0].Resource);
    }

    [Fact]
    public async Task Start_shows_what_is_in_use_without_peeking()
    {
        var (module, provider, states, _) = Create();
        provider.Entries.Add(Exe(PrivacyResource.Microphone, @"C:#a#Zoom.exe", T1));
        provider.Running.Add(@"C:#a#Zoom.exe");

        await module.StartAsync(default);

        Assert.True(provider.Started);
        Assert.True(module.MicrophoneInUse);
        Assert.Null(states.Active.FirstOrDefault(a => a.Id == PrivacyModule.ActivityId));
    }

    [Fact]
    public async Task New_use_peeks_and_ending_dismisses()
    {
        var (module, provider, states, _) = Create();
        await module.StartAsync(default);
        var changes = 0;
        module.Changed += (_, _) => changes++;

        provider.Entries.Add(Exe(PrivacyResource.Camera, @"C:#a#Teams.exe", T1));
        provider.Running.Add(@"C:#a#Teams.exe");
        provider.Raise();

        var activity = Assert.Single(states.Active, a => a.Id == PrivacyModule.ActivityId);
        Assert.True(activity.RequestsPeek);
        Assert.Equal("Teams", activity.Title);
        Assert.True(module.CameraInUse);
        Assert.Equal(1, changes);

        provider.Raise(); // nothing new: no event
        Assert.Equal(1, changes);

        provider.Running.Clear(); // the app exited
        provider.Raise();
        Assert.Empty(module.Active);
        Assert.DoesNotContain(states.Active, a => a.Id == PrivacyModule.ActivityId);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task Peek_can_be_turned_off_and_feature_disabled()
    {
        var (module, provider, states, settings) = Create();
        await module.StartAsync(default);
        settings.Update(s => s with { Privacy = s.Privacy with { PeekOnStart = false } });

        provider.Entries.Add(Exe(PrivacyResource.Microphone, @"C:#a#Zoom.exe", T1));
        provider.Running.Add(@"C:#a#Zoom.exe");
        provider.Raise();
        Assert.True(module.MicrophoneInUse);
        Assert.DoesNotContain(states.Active, a => a.Id == PrivacyModule.ActivityId);

        settings.Update(s => s with { Privacy = s.Privacy with { Enabled = false } });
        Assert.False(provider.Started);
        Assert.Empty(module.Active);

        settings.Update(s => s with { Privacy = s.Privacy with { Enabled = true } });
        Assert.True(provider.Started);
        Assert.True(module.MicrophoneInUse);
        Assert.DoesNotContain(states.Active, a => a.Id == PrivacyModule.ActivityId); // re-enabling never peeks
    }
}
