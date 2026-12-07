using System.Net;
using System.Security.Cryptography;
using System.Text;
using Dynotch.Core.Islands;
using Dynotch.Core.Settings;
using Dynotch.Core.Updates;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Updates;

public class ReleaseParserTests
{
    private const string Hash = "571E589133A77FDA96EFBBA274EFF2BE5E6B58F2F4DF182072EDD9428DCFCC07";

    internal static string Release(string tag = "v0.24.0", string? digest = null, string body = "notes", bool prerelease = false,
        string asset = "Dynotch-Setup-0.24.0-x64.exe", string host = "github.com", long size = 1234) => $$"""
        {
          "tag_name": "{{tag}}",
          "html_url": "https://github.com/Arthuriux/Dynotch/releases/tag/{{tag}}",
          "draft": false,
          "prerelease": {{(prerelease ? "true" : "false")}},
          "body": {{System.Text.Json.JsonSerializer.Serialize(body)}},
          "assets": [
            { "name": "notes.txt", "browser_download_url": "https://github.com/x/notes.txt", "size": 3 },
            { "name": "{{asset}}", "size": {{size}},
              "browser_download_url": "https://{{host}}/Arthuriux/Dynotch/releases/download/{{tag}}/{{asset}}"
              {{(digest is null ? "" : $", \"digest\": \"{digest}\"")}} }
          ]
        }
        """;

    [Theory]
    [InlineData("v0.23.1", "0.23.1")]
    [InlineData("0.23.1", "0.23.1")]
    [InlineData("V1.2", "1.2.0")]
    [InlineData("v0.24.0-beta.1", "0.24.0")]
    [InlineData("0.23.1+abc123", "0.23.1")]
    public void Versions_are_read_from_tags(string tag, string expected) =>
        Assert.Equal(Version.Parse(expected), ReleaseParser.ParseVersion(tag));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("v1")]
    [InlineData("1.2.3.4")]
    public void Other_tags_are_not_versions(string? tag) => Assert.Null(ReleaseParser.ParseVersion(tag));

    [Fact]
    public void The_installer_and_its_digest_are_found()
    {
        var r = ReleaseParser.Parse(Release(digest: "sha256:" + Hash.ToLowerInvariant()))!;
        Assert.Equal(new Version(0, 24, 0), r.Version);
        Assert.Equal("Dynotch-Setup-0.24.0-x64.exe", r.InstallerName);
        Assert.Equal(1234, r.InstallerSize);
        Assert.Equal(Hash, r.Sha256);
        Assert.True(r.CanInstall);
    }

    [Fact]
    public void Older_releases_carry_the_hash_in_their_notes()
    {
        var r = ReleaseParser.Parse(Release(body: $"Instalador...\n\nSHA-256: `{Hash}`\n"))!;
        Assert.Equal(Hash, r.Sha256);
        Assert.True(r.CanInstall);
    }

    [Fact]
    public void Without_a_hash_the_release_is_shown_but_not_installed()
    {
        var r = ReleaseParser.Parse(Release())!;
        Assert.Null(r.Sha256);
        Assert.False(r.CanInstall);
    }

    [Fact]
    public void Downloads_from_other_hosts_are_ignored()
    {
        var r = ReleaseParser.Parse(Release(digest: "sha256:" + Hash, host: "example.com"))!;
        Assert.Null(r.InstallerUrl);
        Assert.False(r.CanInstall);
    }

    [Fact]
    public void Other_assets_are_not_taken_for_the_installer()
    {
        var r = ReleaseParser.Parse(Release(digest: "sha256:" + Hash, asset: "Dynotch-Setup-0.24.0-arm64.exe"))!;
        Assert.Null(r.InstallerUrl);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"tag_name":"nightly","html_url":"https://github.com/a"}""")]
    [InlineData("""{"tag_name":"v1.0.0","html_url":"https://evil.example/a"}""")]
    public void Unexpected_answers_give_nothing(string json) => Assert.Null(ReleaseParser.Parse(json));

    [Fact]
    public void Pre_releases_are_skipped() => Assert.Null(ReleaseParser.Parse(Release(prerelease: true)));
}

public sealed class UpdateModuleTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dynotch-update-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings = new(new NullSettingsStore());

    public UpdateModuleTests() => _states = new IslandStateMachine(_time);

    public void Dispose()
    {
        _states.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private UpdateModule Module(FakeHandler handler, string current = "0.23.1") =>
        new(new HttpClient(handler), _settings, _states, Version.Parse(current), _folder, _time);

    [Fact]
    public async Task A_newer_release_is_available_and_announced_once()
    {
        var handler = new FakeHandler(_ => Json(ReleaseParserTests.Release()));
        var module = Module(handler);

        Assert.Equal(UpdateState.Available, await module.CheckAsync(announce: true));
        Assert.Equal(new Version(0, 24, 0), module.Available!.Version);
        Assert.Equal(UpdateModule.ActivityId, _states.Current?.Id);
        _states.Dismiss(UpdateModule.ActivityId);

        await module.CheckAsync(announce: true);
        Assert.Null(_states.Current); // same version: not announced again
        Assert.NotNull(_settings.Current.General.UpdateCheckedAt);
    }

    [Fact]
    public async Task The_request_says_only_which_Dynotch_is_asking()
    {
        var handler = new FakeHandler(_ => Json(ReleaseParserTests.Release()));
        await Module(handler).CheckAsync();
        var request = Assert.Single(handler.Requests);
        Assert.Equal(UpdateModule.LatestRelease, request.RequestUri);
        Assert.Equal("Dynotch/0.23.1", request.Headers.UserAgent.ToString());
        Assert.Null(request.Headers.Authorization);
    }

    [Theory]
    [InlineData("v0.23.1")]
    [InlineData("v0.22.3")]
    public async Task The_same_or_an_older_release_is_up_to_date(string tag)
    {
        var module = Module(new FakeHandler(_ => Json(ReleaseParserTests.Release(tag: tag))));
        Assert.Equal(UpdateState.UpToDate, await module.CheckAsync(announce: true));
        Assert.Null(module.Available);
        Assert.Null(_states.Current);
    }

    [Fact]
    public async Task No_published_release_is_up_to_date() =>
        Assert.Equal(UpdateState.UpToDate, await Module(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))).CheckAsync());

    [Fact]
    public async Task Network_errors_fail_quietly() =>
        Assert.Equal(UpdateState.Failed, await Module(new FakeHandler(_ => throw new HttpRequestException("offline"))).CheckAsync());

    [Fact]
    public async Task A_download_that_matches_the_hash_is_ready_to_install()
    {
        var bytes = Encoding.UTF8.GetBytes(new string('x', 5000));
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var handler = new FakeHandler(r => r.RequestUri == UpdateModule.LatestRelease
            ? Json(ReleaseParserTests.Release(digest: "sha256:" + hash, size: bytes.Length))
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var module = Module(handler);
        await module.CheckAsync();

        var path = await module.DownloadAsync();
        Assert.NotNull(path);
        Assert.Equal(UpdateState.ReadyToInstall, module.State);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path!));
    }

    [Fact]
    public async Task A_download_that_does_not_match_is_deleted()
    {
        var bytes = Encoding.UTF8.GetBytes(new string('x', 5000));
        var wrong = Convert.ToHexString(SHA256.HashData([1, 2, 3]));
        var handler = new FakeHandler(r => r.RequestUri == UpdateModule.LatestRelease
            ? Json(ReleaseParserTests.Release(digest: "sha256:" + wrong, size: bytes.Length))
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var module = Module(handler);
        await module.CheckAsync();

        Assert.Null(await module.DownloadAsync());
        Assert.Equal(UpdateState.Failed, module.State);
        Assert.Empty(Directory.EnumerateFiles(_folder));
    }

    [Fact]
    public async Task Nothing_is_downloaded_without_a_published_hash()
    {
        var module = Module(new FakeHandler(_ => Json(ReleaseParserTests.Release())));
        await module.CheckAsync();
        Assert.Null(await module.DownloadAsync());
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public async Task Automatic_checks_only_run_while_the_option_is_on()
    {
        var handler = new FakeHandler(_ => Json(ReleaseParserTests.Release()));
        var module = Module(handler);
        await module.StartAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromDays(2));
        Assert.Empty(handler.Requests);

        _settings.Update(s => s with { General = s.General with { CheckForUpdates = true } });
        _time.Advance(TimeSpan.FromMinutes(1));
        await handler.WaitForAsync(1);
        Assert.Single(handler.Requests);

        await module.StopAsync(CancellationToken.None);
    }

    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
            {
                Requests.Add(request);
            }

            return Task.FromResult(respond(request));
        }

        public async Task WaitForAsync(int count)
        {
            for (var i = 0; i < 100 && Requests.Count < count; i++)
            {
                await Task.Delay(20);
            }
        }
    }
}
