using System.Net;
using System.Net.Http.Headers;
using Dynotch.Core.Islands;
using Dynotch.Core.Settings;
using Dynotch.Core.Transfer;
using Dynotch.Infrastructure.Transfer;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Transfer;

public class TransferSecurityTests
{
    [Theory]
    [InlineData("foto.jpg", "foto.jpg")]
    [InlineData("../../Windows/system32/evil.dll", "evil.dll")]
    [InlineData("..\\..\\boot.ini", "boot.ini")]
    [InlineData("a:b*c?.txt", "a_b_c_.txt")]
    [InlineData("...hidden", "hidden")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("com1", "_com1")]
    [InlineData("", "archivo")]
    [InlineData("  ", "archivo")]
    [InlineData("doc\u0007.pdf", "doc_.pdf")]
    public void Safe_file_names(string input, string expected) => Assert.Equal(expected, TransferSecurity.SafeFileName(input));

    [Fact]
    public void Long_names_are_cut_keeping_the_extension()
    {
        var name = TransferSecurity.SafeFileName(new string('a', 400) + ".jpeg");
        Assert.Equal(150, name.Length);
        Assert.EndsWith(".jpeg", name);
    }

    [Fact]
    public void Tokens_and_codes_are_random_and_well_formed()
    {
        var a = TransferSecurity.NewToken();
        Assert.Equal(22, a.Length);
        Assert.NotEqual(a, TransferSecurity.NewToken());
        Assert.All(a, c => Assert.True(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
        var code = TransferSecurity.NewCode();
        Assert.Equal(6, code.Length);
        Assert.All(code, c => Assert.True(char.IsAsciiDigit(c)));
    }

    [Fact]
    public void Unique_paths()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\d\a.jpg" };
        Assert.Equal(@"C:\d\a (2).jpg", TransferSecurity.UniquePath(@"C:\d", "a.jpg", taken.Contains));
    }
}

public class TransferSessionTests
{
    [Fact]
    public void Code_locks_after_five_wrong_attempts()
    {
        var s = new TransferSession(TimeSpan.FromMinutes(5), 100, @"C:\d");
        for (var i = 0; i < TransferSession.MaxCodeAttempts; i++)
        {
            Assert.False(s.TryCode(s.Code == "000000" ? "111111" : "000000"));
        }

        Assert.True(s.IsCodeLocked);
        Assert.False(s.TryCode(s.Code)); // even the right code no longer works
    }

    [Fact]
    public void Expiry_and_close()
    {
        var time = new FakeTimeProvider();
        var s = new TransferSession(TimeSpan.FromMinutes(5), 100, @"C:\d", time);
        Assert.True(s.IsValidToken(s.Token));
        Assert.False(s.IsValidToken(s.Token + "x"));
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.False(s.IsActive);
        Assert.False(s.IsValidToken(s.Token));
        Assert.Equal(TimeSpan.Zero, s.Remaining);
    }
}

public sealed class LocalTransferServerTests : IAsyncLifetime
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dynotch-transfer-" + Guid.NewGuid().ToString("N"));
    private readonly LocalTransferServer _server = new() { BindAddress = IPAddress.Loopback };
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false });
    private TransferSession _session = null!;
    private bool _accept = true;
    private readonly List<IncomingFile> _asked = [];

    public async Task InitializeAsync()
    {
        _session = new TransferSession(TimeSpan.FromMinutes(5), maxBytes: 1024, _folder)
        {
            ConfirmAsync = (file, _) =>
            {
                lock (_asked)
                {
                    _asked.Add(file);
                }

                return Task.FromResult(_accept);
            },
        };
        await _server.StartAsync(_session, 0);
    }

    public async Task DisposeAsync()
    {
        await _server.StopAsync();
        _http.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private Uri Api(string path) => new(_session.Url!, path);

    private static ByteArrayContent Body(int size)
    {
        var content = new ByteArrayContent(Enumerable.Range(0, size).Select(i => (byte)i).ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return content;
    }

    [Fact]
    public async Task Page_requires_the_token()
    {
        var page = await _http.GetAsync(_session.Url);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Dynotch", await page.Content.ReadAsStringAsync());
        Assert.Contains("no-store", page.Headers.CacheControl!.ToString());

        var wrong = await _http.GetAsync(new Uri(_session.CodeUrl!, "s/not-the-token/"));
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
    }

    [Fact]
    public async Task Accepted_upload_is_saved_with_a_safe_name()
    {
        var response = await _http.PutAsync(Api("api/upload?name=" + Uri.EscapeDataString("../secreto.txt")), Body(300));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = Path.Combine(_folder, "secreto.txt");
        Assert.True(File.Exists(saved));
        Assert.Equal(300, new FileInfo(saved).Length);
        Assert.Equal("secreto.txt", _asked.Single().FileName);
        Assert.Equal(300, _asked.Single().SizeBytes);
        var record = _session.Records.Single();
        Assert.Equal(TransferDirection.Received, record.Direction);
        Assert.Empty(Directory.GetFiles(_folder, "*.partial"));

        // Same name again: never overwrites.
        await _http.PutAsync(Api("api/upload?name=secreto.txt"), Body(10));
        Assert.True(File.Exists(Path.Combine(_folder, "secreto (2).txt")));
    }

    [Fact]
    public async Task Rejected_or_too_large_uploads_write_nothing()
    {
        _accept = false;
        var rejected = await _http.PutAsync(Api("api/upload?name=a.bin"), Body(100));
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);

        _accept = true;
        var large = await _http.PutAsync(Api("api/upload?name=b.bin"), Body(2048));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);
        Assert.Single(_asked); // the oversized file was refused before asking
        Assert.False(Directory.Exists(_folder) && Directory.EnumerateFiles(_folder).Any());
    }

    [Fact]
    public async Task Offered_files_can_be_downloaded()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "para el teléfono.txt");
        await File.WriteAllTextAsync(path, "hola");
        var offer = _session.Offer(path, "para el teléfono.txt", 4);

        var list = await _http.GetStringAsync(Api("api/files"));
        Assert.Contains(offer.Id, list);
        var file = await _http.GetAsync(Api("api/files/" + offer.Id));
        Assert.Equal("hola", await file.Content.ReadAsStringAsync());
        Assert.Equal("para el teléfono.txt", file.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Equal(TransferDirection.Sent, _session.Records.Single().Direction);

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync(Api("api/files/nope"))).StatusCode);
    }

    [Fact]
    public async Task Code_form_redirects_to_the_session()
    {
        var form = new FormUrlEncodedContent([new KeyValuePair<string, string>("code", _session.Code)]);
        var ok = await _http.PostAsync(new Uri(_session.CodeUrl!, "code"), form);
        Assert.Equal(HttpStatusCode.SeeOther, ok.StatusCode);
        Assert.Equal($"/s/{_session.Token}/", ok.Headers.Location!.OriginalString);

        var wrong = await _http.PostAsync(new Uri(_session.CodeUrl!, "code"),
            new FormUrlEncodedContent([new KeyValuePair<string, string>("code", _session.Code == "123456" ? "654321" : "123456")]));
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
    }

    [Fact]
    public async Task Closed_sessions_answer_gone()
    {
        _session.Close();
        var response = await _http.GetAsync(_session.Url);
        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
    }

    [Fact]
    public void Request_heads_are_parsed_strictly()
    {
        var head = HttpRequestHead.Parse("PUT /s/t/api/upload?name=a%20b.jpg HTTP/1.1\r\nContent-Length: 12\r\nHost: x")!;
        Assert.Equal("PUT", head.Method);
        Assert.Equal("/s/t/api/upload", head.Path);
        Assert.Equal("a b.jpg", head.Query["name"]);
        Assert.Equal(12, head.ContentLength);
        Assert.Null(HttpRequestHead.Parse("GET /../x HTTP/1.1"));
        Assert.Null(HttpRequestHead.Parse("GET x HTTP/1.1"));
        Assert.Null(HttpRequestHead.Parse("garbage"));
        Assert.Null(HttpRequestHead.Parse("GET / HTTP/1.1\r\nno-colon"));
        Assert.Null(HttpRequestHead.Parse("PUT / HTTP/1.1\r\nContent-Length: -5")!.ContentLength);
    }
}

public class PhoneTransferModuleTests
{
    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class FakeServer : IPhoneTransferProvider
    {
        public int Starts { get; private set; }
        public int Stops { get; private set; }
        public int Port { get; private set; } = -1;

        public Task StartAsync(TransferSession session, int port, CancellationToken cancellationToken = default)
        {
            Starts++;
            Port = port;
            session.Url = new Uri("http://192.168.1.10:5000/s/" + session.Token + "/");
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            Stops++;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Sessions_use_settings_expire_and_never_accept_without_ui()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var states = new IslandStateMachine(time);
        var settings = new SettingsService(new NullSettingsStore(), time);
        settings.Update(s => s with { Transfer = s.Transfer with { LifetimeMinutes = 15, MaxSizeMB = 100, Port = 50123 } });
        var server = new FakeServer();
        var module = new PhoneTransferModule(server, states, settings, @"C:\Users\x\Downloads\Dynotch", time);

        var session = await module.OpenSessionAsync();
        Assert.Same(session, await module.OpenSessionAsync()); // one session at a time
        Assert.Equal(1, server.Starts);
        Assert.Equal(50123, server.Port);
        Assert.Equal(100L * 1024 * 1024, session.MaxBytes);
        Assert.Equal(time.GetUtcNow().AddMinutes(15), session.ExpiresAt);
        Assert.True(states.IsActive(PhoneTransferModule.ActivityId));

        // No confirmation UI attached: incoming files are refused.
        Assert.False(await session.ConfirmAsync!(new IncomingFile("1", "a", 1, "x"), default));
        module.Confirm = (_, _) => Task.FromResult(true);
        Assert.True(await session.ConfirmAsync!(new IncomingFile("1", "a", 1, "x"), default));

        string? received = null;
        module.FileReceived += (_, p) => received = p;
        session.Record(new TransferRecord(TransferDirection.Received, "a.jpg", 10, @"C:\Users\x\Downloads\Dynotch\a.jpg", time.GetUtcNow()));
        Assert.Equal(@"C:\Users\x\Downloads\Dynotch\a.jpg", received);

        time.Advance(TimeSpan.FromMinutes(15));
        for (var i = 0; i < 50 && module.Session is not null; i++)
        {
            await Task.Delay(10);
        }

        Assert.Null(module.Session);
        Assert.True(session.IsClosed);
        Assert.Equal(1, server.Stops);
        Assert.False(states.IsActive(PhoneTransferModule.ActivityId));
    }

    [Fact]
    public void Settings_are_normalized()
    {
        var t = SettingsNormalizer.Normalize(new AppSettings { Transfer = new TransferSettings { LifetimeMinutes = 0, MaxSizeMB = 999999, Port = 80 } }).Transfer;
        Assert.Equal(1, t.LifetimeMinutes);
        Assert.Equal(20480, t.MaxSizeMB);
        Assert.Equal(0, t.Port);
    }
}

public class PhoneDeviceTests
{
    [Theory]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15", "iPhone")]
    [InlineData("Mozilla/5.0 (Linux; Android 14; Pixel 7 Build/UQ1A.240205.004) AppleWebKit/537.36", "Android · Pixel 7")]
    [InlineData("Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 Chrome/131.0 Mobile", "Android")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36", "Windows")]
    [InlineData(null, "?")]
    public void Name_comes_from_the_user_agent(string? userAgent, string expected) =>
        Assert.Equal(expected, PhoneDevice.NameFrom(userAgent));

    [Fact]
    public void Session_tracks_the_phone_and_notices_when_it_leaves()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-04T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var session = new TransferSession(TimeSpan.FromMinutes(10), 100, @"C:\d", time);
        var changes = 0;
        session.Changed += (_, _) => changes++;

        Assert.Null(session.Device);
        Assert.False(session.IsDeviceConnected);

        session.NoteDevice("192.168.1.20", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X)");
        Assert.True(session.IsDeviceConnected);
        Assert.Equal("iPhone", session.Device!.Name);
        Assert.Equal(1, changes);

        time.Advance(TimeSpan.FromSeconds(4));
        session.NoteDevice("192.168.1.20", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X)");
        Assert.Equal(1, changes); // same phone polling: no event

        time.Advance(PhoneDevice.ConnectedWindow);
        Assert.False(session.IsDeviceConnected); // stopped polling

        session.NoteDevice("192.168.1.20", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X)");
        Assert.True(session.IsDeviceConnected);
        Assert.Equal(2, changes); // came back
    }
}
