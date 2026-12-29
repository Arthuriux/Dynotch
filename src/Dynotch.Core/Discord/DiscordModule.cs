using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Music;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Discord;

public enum DiscordStatus
{
    /// <summary>Integration off (default).</summary>
    Disabled,

    /// <summary>Missing client id / secret.</summary>
    NotConfigured,

    /// <summary>The Discord desktop app is not running.</summary>
    DiscordNotRunning,

    /// <summary>Connected to Discord but the user has not authorized Dynotch yet (or the token expired).</summary>
    NeedsAuthorization,

    /// <summary>Waiting for the user to accept in Discord's window.</summary>
    Authorizing,

    /// <summary>Authorized; not in a voice channel.</summary>
    Ready,

    /// <summary>In a voice channel.</summary>
    InVoice,

    /// <summary>Discord refused (e.g. the account is not a tester of the app) — see <see cref="DiscordModule.LastError"/>.</summary>
    Error,
}

/// <summary>Opens the IPC connection to the local Discord client (implemented in Infrastructure).</summary>
public interface IDiscordTransport
{
    /// <summary>A connected duplex stream to Discord, or null when Discord is not running.</summary>
    Task<Stream?> ConnectAsync(CancellationToken cancellationToken);
}

/// <summary>Island payload while in a voice channel.</summary>
public sealed record DiscordVoicePayload(DiscordVoiceSnapshot Voice);

/// <summary>
/// Optional Discord voice controls (spec §33) over Discord's documented local RPC: channel, members, who is speaking,
/// mute, deafen and leave. Needs the user's own Discord application (client id/secret); tokens are kept encrypted
/// (<see cref="ISecretStore"/>). Discord only grants the voice scopes to approved apps or to the app's testers; camera and
/// screen sharing have no RPC commands and are therefore not offered.
/// </summary>
public sealed class DiscordModule : IIslandModule, IAsyncDisposable
{
    public const string ModuleId = "dynotch.discord";
    public const string ActivityId = "dynotch.discord";
    public const string SecretSecret = "discord.secret";
    public const string TokenSecret = "discord.token";
    private static readonly string[] Scopes = ["rpc", "rpc.voice.read", "rpc.voice.write", "identify"];
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(15);
    /// <summary>A name stays this long after the person stops: Discord reports every pause between words.</summary>
    public static readonly TimeSpan TalkingHold = TimeSpan.FromMilliseconds(1200);
    private static readonly TimeSpan AuthorizeTimeout = TimeSpan.FromMinutes(2);

    private readonly IDiscordTransport _transport;
    private readonly HttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly HashSet<string> _speaking = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DiscordMember> _members = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly List<(string Id, DateTimeOffset? Until)> _talking = []; // in the order they started
    private string? _selfId;
    private ITimer? _talkingTimer;
    private Stream? _stream;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<bool>? _ready;
    private string? _channelId;
    private string? _channelName;
    private string? _guildName;
    private bool _selfMute;
    private bool _selfDeaf;
    private ITimer? _retry;
    private long _nonce;

    public DiscordModule(IDiscordTransport transport, HttpClient http, ISecretStore secrets, IslandStateMachine states,
        SettingsService settings, TimeProvider? time = null, ILogger<DiscordModule>? logger = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => ModuleId;

    public DiscordStatus Status { get; private set; } = DiscordStatus.Disabled;

    /// <summary>Message of the last Discord error (already in Discord's words), shown in the settings page.</summary>
    public string? LastError { get; private set; }

    public DiscordVoiceSnapshot? Voice { get; private set; }

    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _settings.Changed += OnSettingsChanged;
        // Silent start: only reuses a stored authorization, never opens Discord's consent window by itself.
        _ = ConnectAsync(interactive: false);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.Changed -= OnSettingsChanged;
        await DisconnectAsync(DiscordStatus.Disabled).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync(DiscordStatus.Disabled));

    /// <summary>
    /// Connects to the local Discord client. <paramref name="interactive"/> = the user pressed "Connect": Discord may show
    /// its authorization window.
    /// </summary>
    public async Task ConnectAsync(bool interactive)
    {
        var s = _settings.Current.Discord;
        if (!s.Enabled)
        {
            SetStatus(DiscordStatus.Disabled);
            return;
        }

        var missingId = string.IsNullOrWhiteSpace(s.ClientId);
        var missingSecret = string.IsNullOrWhiteSpace(_secrets.Get(SecretSecret));
        if (missingId || missingSecret)
        {
            _logger.LogInformation("Discord not configured (client id missing: {MissingId}, secret missing: {MissingSecret}).", missingId, missingSecret);
            SetStatus(DiscordStatus.NotConfigured);
            return;
        }

        // A silent attempt (startup, settings change) never queues; the user's "Connect" waits for one in flight so the
        // click is not lost when it races the automatic attempt triggered by enabling the feature.
        if (!await _connectLock.WaitAsync(interactive ? TimeSpan.FromSeconds(20) : TimeSpan.Zero).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (_stream is not null && Status is DiscordStatus.Ready or DiscordStatus.InVoice)
            {
                return;
            }

            // Already handshaken and only waiting for the user's consent: authorize on the open connection.
            var reuse = interactive && _stream is not null && Status == DiscordStatus.NeedsAuthorization;
            if (!reuse)
            {
                await DisconnectAsync(Status).ConfigureAwait(false);
                _cts = new CancellationTokenSource();
                var stream = await _transport.ConnectAsync(_cts.Token).ConfigureAwait(false);
                if (stream is null)
                {
                    SetStatus(DiscordStatus.DiscordNotRunning);
                    ScheduleRetry();
                    return;
                }

                _stream = stream;
                _ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _ = Task.Run(() => ReadLoopAsync(stream, _cts.Token));
                await DiscordFraming.WriteAsync(stream, DiscordOpcode.Handshake, DiscordFraming.Handshake(s.ClientId.Trim()), _cts.Token).ConfigureAwait(false);
                if (await Task.WhenAny(_ready.Task, Task.Delay(CommandTimeout)).ConfigureAwait(false) != _ready.Task || !_ready.Task.Result)
                {
                    Fail("No READY from Discord.");
                    return;
                }
            }

            if (!await AuthenticateAsync(interactive).ConfigureAwait(false))
            {
                return;
            }

            await SubscribeAsync("VOICE_CHANNEL_SELECT", null).ConfigureAwait(false);
            await SubscribeAsync("VOICE_SETTINGS_UPDATE", null).ConfigureAwait(false);
            await RefreshVoiceSettingsAsync().ConfigureAwait(false);
            await RefreshChannelAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            _logger.LogInformation(ex, "Discord connection lost.");
            await DisconnectAsync(DiscordStatus.DiscordNotRunning).ConfigureAwait(false);
            ScheduleRetry();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Discord connection failed.");
            Fail(ex.Message);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    /// <summary>Forgets the authorization (and disconnects).</summary>
    public async Task SignOutAsync()
    {
        _secrets.Set(TokenSecret, null);
        await DisconnectAsync(DiscordStatus.NeedsAuthorization).ConfigureAwait(false);
    }

    public Task ToggleMuteAsync() => SetVoiceAsync(new { mute = !_selfMute });

    public Task ToggleDeafAsync() => SetVoiceAsync(new { deaf = !_selfDeaf });

    /// <summary>Leaves the voice call (SELECT_VOICE_CHANNEL with a null channel).</summary>
    public async Task LeaveAsync()
    {
        try
        {
            await CommandAsync("SELECT_VOICE_CHANNEL", new JsonObject { ["channel_id"] = null }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Leaving the Discord call failed.");
        }
    }

    // ---------------------------------------------------------------- auth

    private async Task<bool> AuthenticateAsync(bool interactive)
    {
        var token = LoadToken();
        if (token is not null && token.ExpiresAt <= _time.GetUtcNow().AddMinutes(1) && token.RefreshToken is not null)
        {
            token = await ExchangeAsync(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = token.RefreshToken }).ConfigureAwait(false);
        }

        if (token is not null)
        {
            var auth = await TryCommandAsync("AUTHENTICATE", new { access_token = token.AccessToken }).ConfigureAwait(false);
            if (auth.Ok)
            {
                return true;
            }

            _logger.LogInformation("Stored Discord token rejected: {Error}", auth.Error);
        }

        if (!interactive)
        {
            SetStatus(DiscordStatus.NeedsAuthorization);
            return false;
        }

        SetStatus(DiscordStatus.Authorizing);
        var s = _settings.Current.Discord;
        var authorize = await TryCommandAsync("AUTHORIZE", new { client_id = s.ClientId.Trim(), scopes = Scopes }, AuthorizeTimeout).ConfigureAwait(false);
        var code = DiscordPayload.Str(authorize.Data, "code");
        if (!authorize.Ok || code is null)
        {
            Fail(authorize.Error ?? "Authorization was not granted.");
            return false;
        }

        token = await ExchangeAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = s.RedirectUri,
        }).ConfigureAwait(false);
        if (token is null)
        {
            Fail(LastError ?? "Token exchange failed.");
            return false;
        }

        var result = await TryCommandAsync("AUTHENTICATE", new { access_token = token.AccessToken }).ConfigureAwait(false);
        if (!result.Ok)
        {
            Fail(result.Error ?? "AUTHENTICATE failed.");
            return false;
        }

        return true;
    }

    private sealed record StoredToken(string AccessToken, string? RefreshToken, DateTimeOffset ExpiresAt);

    private StoredToken? LoadToken()
    {
        try
        {
            var json = _secrets.Get(TokenSecret);
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<StoredToken>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>OAuth2 token endpoint (form-encoded, client id/secret in the body), then stores the tokens encrypted.</summary>
    private async Task<StoredToken?> ExchangeAsync(Dictionary<string, string> form)
    {
        form["client_id"] = _settings.Current.Discord.ClientId.Trim();
        form["client_secret"] = _secrets.Get(SecretSecret) ?? string.Empty;
        try
        {
            using var response = await _http.PostAsync(new Uri("https://discord.com/api/oauth2/token"), new FormUrlEncodedContent(form)).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var node = DiscordPayload.Parse(body);
            var access = DiscordPayload.Str(node, "access_token");
            if (!response.IsSuccessStatusCode || access is null)
            {
                LastError = DiscordPayload.Str(node, "error_description") ?? DiscordPayload.Str(node, "error") ?? $"HTTP {(int)response.StatusCode}";
                _logger.LogWarning("Discord token exchange failed: {Error}", LastError);
                return null;
            }

            var expires = node?["expires_in"] is JsonValue v && v.TryGetValue<long>(out var secs) ? secs : 604800;
            var token = new StoredToken(access, DiscordPayload.Str(node, "refresh_token"), _time.GetUtcNow().AddSeconds(expires));
            _secrets.Set(TokenSecret, JsonSerializer.Serialize(token));
            return token;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            LastError = ex.Message;
            return null;
        }
    }

    // ---------------------------------------------------------------- voice

    private async Task SetVoiceAsync(object args)
    {
        try
        {
            await CommandAsync("SET_VOICE_SETTINGS", args).ConfigureAwait(false);
            await RefreshVoiceSettingsAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Discord voice setting failed.");
        }
    }

    private async Task RefreshVoiceSettingsAsync()
    {
        var data = await CommandAsync("GET_VOICE_SETTINGS", null).ConfigureAwait(false);
        lock (_gate)
        {
            _selfMute = DiscordPayload.Bool(data, "mute");
            _selfDeaf = DiscordPayload.Bool(data, "deaf");
        }

        Publish();
    }

    private async Task RefreshChannelAsync()
    {
        var previous = _channelId;
        var data = await CommandAsync("GET_SELECTED_VOICE_CHANNEL", null).ConfigureAwait(false);
        var channel = DiscordPayload.Channel(data);
        if (previous is not null && previous != channel?.Id)
        {
            foreach (var evt in ChannelEvents)
            {
                await TryCommandAsync("UNSUBSCRIBE", new { channel_id = previous }, evt: evt).ConfigureAwait(false);
            }
        }

        string? guildName = null;
        if (channel?.GuildId is { } guildId)
        {
            var guild = await TryCommandAsync("GET_GUILD", new { guild_id = guildId }).ConfigureAwait(false);
            guildName = DiscordPayload.Str(guild.Data, "name");
        }

        lock (_gate)
        {
            _channelId = channel?.Id;
            _channelName = channel?.Name;
            _guildName = guildName;
            _members.Clear();
            _speaking.Clear();
            _talking.Clear();
            foreach (var m in channel?.Members ?? [])
            {
                _members[m.Id] = m;
            }
        }

        if (channel is not null && previous != channel.Value.Id)
        {
            foreach (var evt in ChannelEvents)
            {
                await SubscribeAsync(evt, new { channel_id = channel.Value.Id }).ConfigureAwait(false);
            }
        }

        Publish();
    }

    private static readonly string[] ChannelEvents = ["VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP"];

    /// <summary>Applies a DISPATCH event (public for tests).</summary>
    public void HandleEvent(string evt, JsonNode? data)
    {
        switch (evt)
        {
            case "VOICE_CHANNEL_SELECT":
            case "VOICE_SETTINGS_UPDATE":
                _ = evt == "VOICE_CHANNEL_SELECT" ? SafeAsync(RefreshChannelAsync) : SafeAsync(RefreshVoiceSettingsAsync);
                return;
            case "VOICE_STATE_CREATE":
            case "VOICE_STATE_UPDATE":
                if (DiscordPayload.Member(data, _speaking) is { } member)
                {
                    lock (_gate)
                    {
                        _members[member.Id] = member;
                    }
                }

                break;
            case "VOICE_STATE_DELETE":
                if (DiscordPayload.Member(data) is { } gone)
                {
                    lock (_gate)
                    {
                        _members.Remove(gone.Id);
                        _speaking.Remove(gone.Id);
                        _talking.RemoveAll(t => t.Id == gone.Id);
                    }
                }

                break;
            case "SPEAKING_START":
            case "SPEAKING_STOP":
                if (DiscordPayload.Str(data, "user_id") is { } userId)
                {
                    lock (_gate)
                    {
                        var at = _talking.FindIndex(t => t.Id == userId);
                        DateTimeOffset? until = evt == "SPEAKING_START" ? null : _time.GetUtcNow() + TalkingHold;
                        if (at >= 0)
                        {
                            _talking[at] = (userId, until);
                        }
                        else if (until is null)
                        {
                            _talking.Add((userId, null));
                        }

                        if (evt == "SPEAKING_START")
                        {
                            _speaking.Add(userId);
                        }
                        else
                        {
                            _speaking.Remove(userId);
                        }

                        if (_members.TryGetValue(userId, out var m))
                        {
                            _members[userId] = m with { Speaking = evt == "SPEAKING_START" };
                        }
                    }
                }

                break;
            default:
                return;
        }

        Publish();
    }

    private void Publish()
    {
        DiscordVoiceSnapshot? voice;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            _talking.RemoveAll(t => t.Until <= now);
            ScheduleTalkingEnd(now);
            voice = _channelId is null
                ? null
                : new DiscordVoiceSnapshot(_channelId, _channelName ?? "Voice", _guildName,
                    _members.Values.OrderByDescending(m => m.Speaking).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(),
                    _selfMute, _selfDeaf)
                {
                    Talking = _talking.Where(t => t.Id != _selfId && _members.ContainsKey(t.Id)).Select(t => _members[t.Id].Name).ToArray(),
                    SelfTalking = _talking.Any(t => t.Id == _selfId),
                };
        }

        Voice = voice;
        if (voice is null)
        {
            _states.Dismiss(ActivityId);
            SetStatus(DiscordStatus.Ready);
            return;
        }

        var wasInVoice = _states.IsActive(ActivityId);
        _states.Post(new IslandActivity
        {
            Id = ActivityId,
            Kind = IslandActivityKind.SystemEvent,
            Priority = IslandPriority.High, // spec §38: Discord call = HIGH
            RequestsPeek = !wasInVoice,
            Glyph = VoiceGlyph(voice),
            Title = voice.ChannelName,
            Subtitle = Loc.Format("Discord_Members", voice.Members.Count) + (voice.GuildName is null ? string.Empty : " · " + voice.GuildName),
            Payload = new DiscordVoicePayload(voice),
        });
        SetStatus(DiscordStatus.InVoice);
    }

    /// <summary>Headphones when deafened (the island draws a slash over them), a crossed-out microphone when muted.</summary>
    public static string VoiceGlyph(DiscordVoiceSnapshot voice) =>
        voice.SelfDeaf ? "\uE7F6" : voice.SelfMute ? "\uEC54" : "\uE720";

    /// <summary>Publishes again when the next held name expires. Call inside the lock.</summary>
    private void ScheduleTalkingEnd(DateTimeOffset now)
    {
        _talkingTimer?.Dispose();
        _talkingTimer = null;
        if (_talking.Min(t => t.Until) is { } next)
        {
            _talkingTimer = _time.CreateTimer(_ =>
            {
                if (Voice is not null) // the call may have ended meanwhile
                {
                    Publish();
                }
            }, null, next - now + TimeSpan.FromMilliseconds(10), Timeout.InfiniteTimeSpan);
        }
    }

    // ---------------------------------------------------------------- transport

    private async Task ReadLoopAsync(Stream stream, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var frame = await DiscordFraming.ReadAsync(stream, ct).ConfigureAwait(false);
                if (frame is null)
                {
                    break;
                }

                var (opcode, json) = frame.Value;
                if (opcode == DiscordOpcode.Ping)
                {
                    await WriteAsync(DiscordOpcode.Pong, json, ct).ConfigureAwait(false);
                    continue;
                }

                if (opcode == DiscordOpcode.Close)
                {
                    LastError = DiscordPayload.Str(DiscordPayload.Parse(json), "message");
                    break;
                }

                var node = DiscordPayload.Parse(json);
                var cmd = DiscordPayload.Str(node, "cmd");
                var evt = DiscordPayload.Str(node, "evt");
                var nonce = DiscordPayload.Str(node, "nonce");
                if (cmd == "DISPATCH" && evt == "READY")
                {
                    _selfId = DiscordPayload.Str(node?["data"]?["user"], "id");
                    _ready?.TrySetResult(true);
                }
                else if (nonce is not null && _pending.TryRemove(nonce, out var waiter))
                {
                    waiter.TrySetResult(node);
                }
                else if (cmd == "DISPATCH" && evt is not null)
                {
                    HandleEvent(evt, node?["data"]);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }

        _ready?.TrySetResult(false);
        foreach (var waiter in _pending.Values)
        {
            waiter.TrySetResult(null);
        }

        _pending.Clear();
        if (!ct.IsCancellationRequested)
        {
            _logger.LogInformation("Discord closed the connection.");
            await DisconnectAsync(LastError is null ? DiscordStatus.DiscordNotRunning : DiscordStatus.Error).ConfigureAwait(false);
            ScheduleRetry();
        }
    }

    private async Task<JsonNode?> CommandAsync(string cmd, object? args, string? evt = null)
    {
        var result = await TryCommandAsync(cmd, args, null, evt).ConfigureAwait(false);
        if (!result.Ok)
        {
            throw new InvalidOperationException($"{cmd}: {result.Error}");
        }

        return result.Data;
    }

    private Task SubscribeAsync(string evt, object? args) => TryCommandAsync("SUBSCRIBE", args, evt: evt);

    /// <summary>Sends a command and waits for the response with the same nonce. Errors come back as evt "ERROR".</summary>
    private async Task<(bool Ok, JsonNode? Data, string? Error)> TryCommandAsync(string cmd, object? args, TimeSpan? timeout = null, string? evt = null)
    {
        var stream = _stream ?? throw new IOException("Not connected.");
        var nonce = Interlocked.Increment(ref _nonce).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var waiter = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[nonce] = waiter;
        await WriteAsync(DiscordOpcode.Frame, DiscordFraming.Command(cmd, args, nonce, evt), _cts?.Token ?? default).ConfigureAwait(false);
        var finished = await Task.WhenAny(waiter.Task, Task.Delay(timeout ?? CommandTimeout)).ConfigureAwait(false);
        _pending.TryRemove(nonce, out _);
        if (finished != waiter.Task || waiter.Task.Result is not { } response)
        {
            return (false, null, "timeout");
        }

        if (DiscordPayload.Str(response, "evt") == "ERROR")
        {
            var error = DiscordPayload.Str(response["data"], "message") ?? "error";
            return (false, response["data"], error);
        }

        return (true, response["data"], null);
    }

    private async Task WriteAsync(DiscordOpcode opcode, string json, CancellationToken ct)
    {
        var stream = _stream ?? throw new IOException("Not connected.");
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await DiscordFraming.WriteAsync(stream, opcode, json, ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task DisconnectAsync(DiscordStatus status)
    {
        _cts?.Cancel();
        var stream = _stream;
        _stream = null;
        if (stream is not null)
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }

        lock (_gate)
        {
            _channelId = null;
            _members.Clear();
            _speaking.Clear();
            _talking.Clear();
            _talkingTimer?.Dispose();
            _talkingTimer = null;
        }

        Voice = null;
        _states.Dismiss(ActivityId);
        SetStatus(status);
    }

    private void ScheduleRetry()
    {
        if (!_settings.Current.Discord.Enabled)
        {
            return;
        }

        _retry?.Dispose();
        _retry = _time.CreateTimer(_ => _ = ConnectAsync(interactive: false), null, TimeSpan.FromSeconds(30), Timeout.InfiniteTimeSpan);
    }

    private void Fail(string message)
    {
        LastError = message;
        _logger.LogWarning("Discord: {Error}", message);
        _ = DisconnectAsync(DiscordStatus.Error);
    }

    private void SetStatus(DiscordStatus status)
    {
        if (Status == status)
        {
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        _logger.LogInformation("Discord status {Previous} -> {Status}.", Status, status);
        Status = status;
        if (status is DiscordStatus.Ready or DiscordStatus.InVoice)
        {
            LastError = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Discord == e.Current.Discord)
        {
            return;
        }

        _ = e.Current.Discord.Enabled ? ConnectAsync(interactive: false) : DisconnectAsync(DiscordStatus.Disabled);
    }

    private async Task SafeAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Discord refresh failed.");
        }
    }
}
