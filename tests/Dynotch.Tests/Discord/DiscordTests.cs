using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dynotch.Core.Discord;
using Dynotch.Core.Islands;
using Dynotch.Core.Music;
using Dynotch.Core.Settings;

namespace Dynotch.Tests.Discord;

public class DiscordFramingTests
{
    [Fact]
    public async Task Frames_round_trip_and_match_the_documented_header()
    {
        using var stream = new MemoryStream();
        await DiscordFraming.WriteAsync(stream, DiscordOpcode.Handshake, DiscordFraming.Handshake("123456789012345678"));
        var bytes = stream.ToArray();
        // Documented layout: [00 00 00 00] opcode 0 (handshake), then the payload length (little-endian), then the JSON.
        Assert.Equal([0, 0, 0, 0, (byte)(bytes.Length - 8), 0, 0, 0], bytes[..8]);
        Assert.Equal("""{"v":1,"client_id":"123456789012345678"}""", System.Text.Encoding.UTF8.GetString(bytes, 8, bytes.Length - 8));

        stream.Position = 0;
        var frame = await DiscordFraming.ReadAsync(stream);
        Assert.Equal(DiscordOpcode.Handshake, frame!.Value.Opcode);
        Assert.Null(await DiscordFraming.ReadAsync(stream));

        using var bad = new MemoryStream([9, 0, 0, 0, 1, 0, 0, 0, (byte)'x']); // unknown opcode
        Assert.Null(await DiscordFraming.ReadAsync(bad));
    }

    [Fact]
    public void Commands_and_payloads()
    {
        var cmd = JsonNode.Parse(DiscordFraming.Command("SUBSCRIBE", new { channel_id = "5" }, "7", "SPEAKING_START"))!;
        Assert.Equal("SUBSCRIBE", (string?)cmd["cmd"]);
        Assert.Equal("SPEAKING_START", (string?)cmd["evt"]);
        Assert.Equal("5", (string?)cmd["args"]!["channel_id"]);
        Assert.Equal("7", (string?)cmd["nonce"]);

        var member = DiscordPayload.Member(JsonNode.Parse("""
            {"voice_state":{"mute":false,"deaf":false,"self_mute":true,"self_deaf":false,"suppress":false},
             "user":{"id":"1","username":"ana","avatar":null},"nick":"Ana","volume":100,"mute":false}
            """), new HashSet<string> { "1" })!;
        Assert.Equal("Ana", member.Name);
        Assert.True(member.Muted);
        Assert.False(member.Deafened);
        Assert.True(member.Speaking);
        Assert.Null(DiscordPayload.Member(JsonNode.Parse("""{"user":{}}""")));
        Assert.Null(DiscordPayload.Channel(null));
    }
}

/// <summary>A fake Discord client on a real named pipe, answering per the documented RPC protocol.</summary>
internal sealed class FakeDiscord : IDiscordTransport, IAsyncDisposable
{
    private readonly string _name = "dynotch-test-" + Guid.NewGuid().ToString("N");
    private NamedPipeServerStream? _server;
    private Task? _loop;

    public List<JsonNode> Received { get; } = [];
    public bool Mute { get; set; }
    public bool InChannel { get; set; } = true;
    public bool RejectToken { get; set; }

    public async Task<Stream?> ConnectAsync(CancellationToken cancellationToken)
    {
        _server = new NamedPipeServerStream(_name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var client = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accept = _server.WaitForConnectionAsync(cancellationToken);
        await client.ConnectAsync(2000, cancellationToken);
        await accept;
        _loop = Task.Run(() => ServeAsync(_server));
        return client;
    }

    public async Task SendEventAsync(string evt, object data) =>
        await DiscordFraming.WriteAsync(_server!, DiscordOpcode.Frame, JsonSerializer.Serialize(new { cmd = "DISPATCH", evt, data }));

    private async Task ServeAsync(Stream s)
    {
        while (await DiscordFraming.ReadAsync(s) is { } frame)
        {
            var node = JsonNode.Parse(frame.Json)!;
            lock (Received)
            {
                Received.Add(node);
            }

            if (frame.Opcode == DiscordOpcode.Handshake)
            {
                await DiscordFraming.WriteAsync(s, DiscordOpcode.Frame, """{"cmd":"DISPATCH","evt":"READY","data":{"v":1,"user":{"id":"9","username":"yo"}}}""");
                continue;
            }

            var cmd = (string?)node["cmd"];
            var nonce = (string?)node["nonce"];
            object? data = cmd switch
            {
                "AUTHENTICATE" when RejectToken => null,
                "AUTHENTICATE" => new { user = new { id = "9", username = "yo" }, scopes = new[] { "rpc" } },
                "GET_VOICE_SETTINGS" => new { mute = Mute, deaf = false },
                "SET_VOICE_SETTINGS" => SetMute(node),
                "GET_SELECTED_VOICE_CHANNEL" => InChannel
                    ? new
                    {
                        id = "500", name = "General", guild_id = "42",
                        voice_states = new object[]
                        {
                            new { voice_state = new { self_mute = false }, user = new { id = "1", username = "ana" }, nick = "Ana" },
                            new { voice_state = new { self_mute = true }, user = new { id = "2", username = "beto" } },
                        },
                    }
                    : null,
                "GET_GUILD" => new { id = "42", name = "Amigos" },
                "SELECT_VOICE_CHANNEL" => LeaveChannel(),
                _ => new { evt = (string?)node["evt"] },
            };
            var response = cmd == "AUTHENTICATE" && RejectToken
                ? JsonSerializer.Serialize(new { cmd, nonce, evt = "ERROR", data = new { code = 4009, message = "Invalid token" } })
                : JsonSerializer.Serialize(new { cmd, nonce, data });
            await DiscordFraming.WriteAsync(s, DiscordOpcode.Frame, response);
        }
    }

    private object SetMute(JsonNode node)
    {
        if (node["args"]?["mute"] is JsonValue v)
        {
            Mute = v.GetValue<bool>();
        }

        return new { mute = Mute };
    }

    private object? LeaveChannel()
    {
        InChannel = false;
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }

        if (_loop is not null)
        {
            await Task.WhenAny(_loop, Task.Delay(1000));
        }
    }
}

internal sealed class MemorySecrets : ISecretStore
{
    public Dictionary<string, string> Values { get; } = [];
    public string? Get(string name) => Values.GetValueOrDefault(name);
    public void Set(string name, string? value)
    {
        if (value is null)
        {
            Values.Remove(name);
        }
        else
        {
            Values[name] = value;
        }
    }
}

public class DiscordModuleTests
{
    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private static (DiscordModule Module, IslandStateMachine States, SettingsService Settings, MemorySecrets Secrets) Rig(FakeDiscord discord, bool withToken = true)
    {
        var states = new IslandStateMachine();
        var settings = new SettingsService(new NullSettingsStore());
        settings.Update(s => s with { Discord = s.Discord with { Enabled = true, ClientId = "123456789012345678" } });
        var secrets = new MemorySecrets();
        secrets.Set(DiscordModule.SecretSecret, "secret");
        if (withToken)
        {
            secrets.Set(DiscordModule.TokenSecret, JsonSerializer.Serialize(new { AccessToken = "tok", RefreshToken = "ref", ExpiresAt = DateTimeOffset.UtcNow.AddDays(3) }));
        }

        var module = new DiscordModule(discord, new HttpClient(), secrets, states, settings);
        return (module, states, settings, secrets);
    }

    [Fact]
    public async Task Stored_token_connects_and_shows_the_call()
    {
        await using var discord = new FakeDiscord();
        var (module, states, _, _) = Rig(discord);
        await module.ConnectAsync(interactive: false);

        await Until(() => module.Status == DiscordStatus.InVoice);
        var voice = module.Voice!;
        Assert.Equal("General", voice.ChannelName);
        Assert.Equal("Amigos", voice.GuildName);
        Assert.Equal(2, voice.Members.Count);
        var activity = states.Current!;
        Assert.Equal(DiscordModule.ActivityId, activity.Id);
        Assert.Equal(IslandPriority.High, activity.Priority);
        Assert.IsType<DiscordVoicePayload>(activity.Payload);
        Assert.Contains(discord.Received, n => (string?)n["cmd"] == "AUTHENTICATE" && (string?)n["args"]!["access_token"] == "tok");
        Assert.Contains(discord.Received, n => (string?)n["cmd"] == "SUBSCRIBE" && (string?)n["evt"] == "SPEAKING_START" && (string?)n["args"]!["channel_id"] == "500");

        // Speaking events highlight the member.
        await discord.SendEventAsync("SPEAKING_START", new { user_id = "2" });
        await Until(() => module.Voice!.Members.First().Id == "2" && module.Voice.Members.First().Speaking);

        // Mute goes through SET_VOICE_SETTINGS and is read back.
        await module.ToggleMuteAsync();
        await Until(() => module.Voice!.SelfMute);
        Assert.True(discord.Mute);

        // Leaving: SELECT_VOICE_CHANNEL with a null channel, then the call disappears.
        await module.LeaveAsync();
        Assert.Contains(discord.Received, n => (string?)n["cmd"] == "SELECT_VOICE_CHANNEL" && n["args"]!["channel_id"] is null);
        await discord.SendEventAsync("VOICE_CHANNEL_SELECT", new { channel_id = (string?)null, guild_id = (string?)null });
        await Until(() => module.Status == DiscordStatus.Ready);
        Assert.Null(states.Current);
    }

    [Fact]
    public async Task Shows_who_is_talking_and_holds_the_name_between_words()
    {
        await using var discord = new FakeDiscord();
        var (module, states, _, _) = Rig(discord);
        await module.ConnectAsync(interactive: false);
        await Until(() => module.Status == DiscordStatus.InVoice);
        Assert.Equal("General", module.Voice!.Headline);

        await discord.SendEventAsync("SPEAKING_START", new { user_id = "2" });
        await discord.SendEventAsync("SPEAKING_START", new { user_id = "1" });
        await Until(() => module.Voice!.Headline == "beto, Ana"); // in the order they started
        await discord.SendEventAsync("SPEAKING_START", new { user_id = "9" }); // the user: lights the icon, not the name
        await Until(() => module.Voice!.SelfTalking);
        Assert.Equal("beto, Ana", module.Voice!.Headline);

        await discord.SendEventAsync("SPEAKING_STOP", new { user_id = "2" });
        await Until(() => !module.Voice!.Members.Single(m => m.Id == "2").Speaking);
        Assert.Equal("beto, Ana", module.Voice!.Headline); // still held
        await Until(() => module.Voice!.Headline == "Ana"); // and gone by itself, without another event
        await discord.SendEventAsync("SPEAKING_STOP", new { user_id = "1" });
        await Until(() => module.Voice!.Headline == "General");
        Assert.IsType<DiscordVoicePayload>(states.Current!.Payload);
    }

    [Fact]
    public void Voice_glyphs_and_headline()
    {
        var voice = new DiscordVoiceSnapshot("5", "General", null, [], SelfMute: false, SelfDeaf: false);
        var on = DiscordModule.VoiceGlyph(voice);
        var muted = DiscordModule.VoiceGlyph(voice with { SelfMute = true });
        var deaf = DiscordModule.VoiceGlyph(voice with { SelfMute = true, SelfDeaf = true });
        Assert.Equal(3, new[] { on, muted, deaf }.Distinct().Count());
        Assert.Equal("Ana, Beto +2", (voice with { Talking = ["Ana", "Beto", "Caro", "Dani"] }).Headline);
    }

    [Fact]
    public async Task Without_authorization_it_never_opens_discords_window_by_itself()
    {
        await using var discord = new FakeDiscord();
        var (module, _, _, _) = Rig(discord, withToken: false);
        await module.ConnectAsync(interactive: false);
        Assert.Equal(DiscordStatus.NeedsAuthorization, module.Status);
        Assert.DoesNotContain(discord.Received, n => (string?)n["cmd"] == "AUTHORIZE");
    }

    [Fact]
    public async Task Connect_click_is_not_lost_while_a_silent_attempt_is_running()
    {
        await using var discord = new FakeDiscord();
        var (module, _, _, _) = Rig(discord, withToken: false);
        // Enabling the feature starts a silent attempt; the user's click right after must still reach AUTHORIZE.
        await Task.WhenAll(module.ConnectAsync(interactive: false), module.ConnectAsync(interactive: true));
        Assert.Contains(discord.Received, n => (string?)n["cmd"] == "AUTHORIZE");
    }

    [Fact]
    public async Task Rejected_token_asks_for_authorization()
    {
        await using var discord = new FakeDiscord { RejectToken = true };
        var (module, _, _, secrets) = Rig(discord);
        await module.ConnectAsync(interactive: false);
        Assert.Equal(DiscordStatus.NeedsAuthorization, module.Status);
        Assert.True(secrets.Values.ContainsKey(DiscordModule.TokenSecret));
    }

    [Fact]
    public async Task Missing_configuration_or_disabled()
    {
        await using var discord = new FakeDiscord();
        var (module, _, settings, secrets) = Rig(discord);
        secrets.Set(DiscordModule.SecretSecret, null);
        await module.ConnectAsync(interactive: true);
        Assert.Equal(DiscordStatus.NotConfigured, module.Status);

        settings.Update(s => s with { Discord = s.Discord with { Enabled = false } });
        await module.ConnectAsync(interactive: true);
        Assert.Equal(DiscordStatus.Disabled, module.Status);
    }

    [Fact]
    public void Settings_are_normalized()
    {
        var d = SettingsNormalizer.Normalize(new AppSettings { Discord = new DiscordSettings { ClientId = "abc", RedirectUri = "javascript:x" } }).Discord;
        Assert.Equal(string.Empty, d.ClientId);
        Assert.Equal("http://127.0.0.1", d.RedirectUri);
        Assert.False(d.Enabled);
        Assert.Equal("123", SettingsNormalizer.Normalize(new AppSettings { Discord = new DiscordSettings { ClientId = " 123 " } }).Discord.ClientId);
    }
}
