using Dynotch.Core.Browser;
using Dynotch.Core.Islands;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Browser;

public class DownloadMessageTests
{
    private const string Progress = """
        {"type":"download","id":42,"browser":"Brave","name":"setup.zip","path":"C:\\Users\\x\\Downloads\\setup.zip",
         "total":1000,"received":720,"speed":8400000,"eta":12,"state":"in_progress","paused":false,"canResume":true}
        """;

    [Fact]
    public void Parses_progress()
    {
        var d = DownloadMessage.Parse("c1", Progress)!;
        Assert.Equal("c1:42", d.Key);
        Assert.Equal(42, d.NativeId);
        Assert.Equal("Brave", d.Browser);
        Assert.Equal("setup.zip", d.FileName);
        Assert.Equal(@"C:\Users\x\Downloads\setup.zip", d.Path);
        Assert.Equal(0.72, d.Progress, 3);
        Assert.Equal(DownloadState.InProgress, d.State);
        Assert.Equal(TimeSpan.FromSeconds(12), d.Remaining);
        Assert.True(d.CanResume);
        Assert.Equal("72% · 8.0 MB/s · 0:12", BrowserDownloadsModule.Describe(d));
    }

    [Fact]
    public void Paused_complete_and_unknown_size()
    {
        Assert.Equal(DownloadState.Paused, DownloadMessage.Parse("c", Progress.Replace("\"paused\":false", "\"paused\":true"))!.State);
        Assert.Equal(DownloadState.Completed, DownloadMessage.Parse("c", Progress.Replace("in_progress", "complete"))!.State);
        var unknown = DownloadMessage.Parse("c", """{"type":"download","id":1,"total":-1,"received":2048,"state":"in_progress"}""")!;
        Assert.Equal(0, unknown.Progress);
        Assert.Equal("download", unknown.FileName);
        Assert.StartsWith("2 KB", BrowserDownloadsModule.Describe(unknown));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"type":"hello","browser":"Chrome"}""")]
    [InlineData("""{"type":"download","id":"1","state":"in_progress"}""")]
    [InlineData("""{"type":"download","id":-3,"state":"in_progress"}""")]
    [InlineData("""{"type":"download","id":1,"state":"run_calc"}""")]
    public void Invalid_messages_are_ignored(string json) => Assert.Null(DownloadMessage.Parse("c", json));

    [Fact]
    public void Unsafe_fields_are_cleaned()
    {
        var d = DownloadMessage.Parse("c", """{"type":"download","id":1,"name":"a\u0007b.exe","path":"relative\\x.exe","eta":-5,"speed":-1,"state":"in_progress"}""")!;
        Assert.Equal("ab.exe", d.FileName);
        Assert.Null(d.Path);
        Assert.Null(d.Remaining);
        Assert.Equal(0, d.BytesPerSecond);
        Assert.Null(DownloadMessage.Parse("c", new string('x', DownloadMessage.MaxMessageBytes + 1)));
    }

    [Fact]
    public void Only_whitelisted_commands_exist()
    {
        Assert.Equal("""{"type":"command","action":"pause","id":7}""", DownloadMessage.Command("pause", 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => DownloadMessage.Command("open", 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => DownloadMessage.Command("exec", 7));
    }
}

public class MessageFramingTests
{
    [Fact]
    public async Task Round_trip_and_limits()
    {
        using var stream = new MemoryStream();
        await MessageFraming.WriteAsync(stream, """{"a":"ñ"}""");
        await MessageFraming.WriteAsync(stream, "{}");
        stream.Position = 0;
        Assert.Equal("""{"a":"ñ"}""", await MessageFraming.ReadAsync(stream));
        Assert.Equal("{}", await MessageFraming.ReadAsync(stream));
        Assert.Null(await MessageFraming.ReadAsync(stream)); // end of stream

        using var bad = new MemoryStream([0xFF, 0xFF, 0xFF, 0x7F, 1, 2]); // 2 GB length
        Assert.Null(await MessageFraming.ReadAsync(bad));
        using var truncated = new MemoryStream([10, 0, 0, 0, (byte)'{']);
        Assert.Null(await MessageFraming.ReadAsync(truncated));
    }
}

public class BrowserDownloadsModuleTests
{
    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class FakeChannel : IBrowserIntegration
    {
        public List<(string Connection, string Json)> Sent { get; } = [];
        public event EventHandler<(string Connection, string Json)>? MessageReceived;
        public event EventHandler<string>? Disconnected;
        public Task SendAsync(string connection, string json, CancellationToken cancellationToken = default)
        {
            Sent.Add((connection, json));
            return Task.CompletedTask;
        }

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public void Receive(string connection, string json) => MessageReceived?.Invoke(this, (connection, json));
        public void Drop(string connection) => Disconnected?.Invoke(this, connection);
    }

    private static string Msg(int id, string state, long received = 500, bool paused = false) =>
        $$"""{"type":"download","id":{{id}},"browser":"Chrome","name":"f{{id}}.zip","path":"C:\\d\\f{{id}}.zip","total":1000,"received":{{received}},"speed":1000,"state":"{{state}}","paused":{{(paused ? "true" : "false")}},"canResume":true}""";

    private static (BrowserDownloadsModule Module, FakeChannel Channel, IslandStateMachine States, SettingsService Settings) Rig()
    {
        var time = new FakeTimeProvider();
        var states = new IslandStateMachine(time);
        var settings = new SettingsService(new NullSettingsStore(), time);
        var channel = new FakeChannel();
        var module = new BrowserDownloadsModule(channel, states, settings);
        return (module, channel, states, settings);
    }

    [Fact]
    public async Task Downloads_show_progress_then_completion()
    {
        var (module, channel, states, _) = Rig();
        await module.StartAsync(default);
        channel.Receive("c1", """{"type":"hello","browser":"Chrome"}""");
        Assert.True(module.ExtensionSeen);

        // Music is playing (Normal priority).
        states.Post(new IslandActivity { Id = "music", Kind = IslandActivityKind.Media, Priority = IslandPriority.Normal, Title = "Canción" });

        channel.Receive("c1", Msg(5, "in_progress"));
        var start = states.Current!; // short start notice wins over music
        Assert.Equal(BrowserDownloadsModule.ActivityPrefix + "c1:5.start", start.Id);
        Assert.True(start.RequestsPeek);
        Assert.Equal(BrowserDownloadsModule.StartNoticeDuration, start.Duration);
        var progress = states.Active.Single(x => x.Id == BrowserDownloadsModule.ActivityPrefix + "c1:5");
        Assert.Equal(IslandPriority.Low, progress.Priority);
        Assert.Null(progress.Duration);
        Assert.Contains("50%", progress.Subtitle);

        // Progress updates never take the island from the music.
        states.Dismiss(BrowserDownloadsModule.ActivityPrefix + "c1:5.start");
        channel.Receive("c1", Msg(5, "in_progress", received: 900));
        Assert.Equal("music", states.Current!.Id);
        Assert.Contains("90%", states.Active.Single(x => x.Id == BrowserDownloadsModule.ActivityPrefix + "c1:5").Subtitle);

        // Completion is shown above the music for a few seconds.
        channel.Receive("c1", Msg(5, "complete", received: 1000));
        Assert.Equal(BrowserDownloadsModule.ActivityPrefix + "c1:5", states.Current!.Id);
        Assert.Equal(TimeSpan.FromSeconds(8), states.Current!.Duration);
        Assert.Equal(@"C:\d\f5.zip", Assert.IsType<DownloadPayload>(states.Current!.Payload).Download.Path);

        // Without music, the progress is what the island shows.
        states.Dismiss("music");
        channel.Receive("c1", Msg(6, "in_progress"));
        states.Dismiss(BrowserDownloadsModule.ActivityPrefix + "c1:6.start");
        states.Dismiss(BrowserDownloadsModule.ActivityPrefix + "c1:5");
        Assert.Equal(BrowserDownloadsModule.ActivityPrefix + "c1:6", states.Current!.Id);
    }

    [Fact]
    public async Task Old_completed_downloads_reported_at_browser_start_are_not_announced()
    {
        var (module, channel, states, _) = Rig();
        await module.StartAsync(default);
        channel.Receive("c1", """{"type":"hello","browser":"Brave"}""");

        // The browser rechecks yesterday's downloads when it starts: each arrives as "complete".
        channel.Receive("c1", Msg(1, "complete", received: 1000));
        channel.Receive("c1", Msg(2, "complete", received: 1000));
        Assert.Empty(states.Active);
        Assert.Empty(module.Downloads);

        // A download that finishes in this run is still announced, once.
        channel.Receive("c1", Msg(3, "in_progress"));
        channel.Receive("c1", Msg(3, "complete", received: 1000));
        Assert.Equal(BrowserDownloadsModule.ActivityPrefix + "c1:3", states.Current!.Id);
        states.Dismiss(BrowserDownloadsModule.ActivityPrefix + "c1:3");
        channel.Receive("c1", Msg(3, "complete", received: 1000));
        Assert.DoesNotContain(states.Active, a => a.Id == BrowserDownloadsModule.ActivityPrefix + "c1:3");
    }

    [Fact]
    public async Task Connected_browsers_follow_hello_and_disconnect()
    {
        var (module, channel, _, _) = Rig();
        await module.StartAsync(default);
        Assert.Empty(module.ConnectedBrowsers);
        channel.Receive("a", """{"type":"hello","browser":"Brave","version":"1.1.0"}""");
        channel.Receive("b", """{"type":"hello","browser":"Edge"}""");
        Assert.Equal(["Brave", "Edge"], module.ConnectedBrowsers);
        for (var i = 0; i < 50 && channel.Sent.Count < 2; i++)
        {
            await Task.Delay(10);
        }

        Assert.Contains(("a", DownloadMessage.Welcome), channel.Sent);
        channel.Drop("a");
        Assert.Equal(["Edge"], module.ConnectedBrowsers);
        Assert.Null(DownloadMessage.HelloBrowser("""{"type":"download","id":1}"""));
    }

    [Fact]
    public async Task Commands_go_to_the_right_browser()
    {
        var (module, channel, _, _) = Rig();
        await module.StartAsync(default);
        channel.Receive("edge", Msg(9, "in_progress"));
        await module.PauseAsync("edge:9");
        await module.CancelAsync("edge:9");
        await module.ResumeAsync("nope:1");
        Assert.Equal([("edge", """{"type":"command","action":"pause","id":9}"""), ("edge", """{"type":"command","action":"cancel","id":9}""")], channel.Sent);
    }

    [Fact]
    public async Task Cancelled_or_disconnected_downloads_disappear()
    {
        var (module, channel, states, _) = Rig();
        await module.StartAsync(default);
        channel.Receive("c1", Msg(1, "in_progress"));
        channel.Receive("c1", Msg(1, "interrupted"));
        Assert.Empty(module.Downloads);
        Assert.Null(states.Current);

        channel.Receive("c2", Msg(2, "in_progress"));
        channel.Drop("c2");
        Assert.Empty(module.Downloads);
        Assert.Null(states.Current);
    }

    [Fact]
    public async Task Disabled_setting_ignores_the_extension()
    {
        var (module, channel, states, settings) = Rig();
        settings.Update(s => s with { Browser = s.Browser with { Enabled = false } });
        await module.StartAsync(default);
        channel.Receive("c1", Msg(1, "in_progress"));
        Assert.Empty(module.Downloads);
        Assert.Null(states.Current);
    }
}
