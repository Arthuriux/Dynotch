using System.Text.Json;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Dynotch.Core.Transfer;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Browser;

public enum DownloadState
{
    InProgress,
    Paused,
    Completed,
    Interrupted,
}

/// <summary>A browser download as reported by the extension (validated).</summary>
public sealed record BrowserDownload(
    string Key,
    int NativeId,
    string Connection,
    string Browser,
    string FileName,
    string? Path,
    long TotalBytes,
    long ReceivedBytes,
    double BytesPerSecond,
    TimeSpan? Remaining,
    DownloadState State,
    bool CanResume)
{
    public double Progress => TotalBytes > 0 ? Math.Clamp((double)ReceivedBytes / TotalBytes, 0, 1) : 0;
}

/// <summary>Island payload of a download.</summary>
public sealed record DownloadPayload(BrowserDownload Download);

/// <summary>Messages exchanged with the extension (through the native host) as JSON lines.</summary>
public interface IBrowserIntegration
{
    /// <summary>(connection id, JSON message) from an extension.</summary>
    event EventHandler<(string Connection, string Json)>? MessageReceived;

    event EventHandler<string>? Disconnected;

    Task SendAsync(string connection, string json, CancellationToken cancellationToken = default);

    Task StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync();
}

/// <summary>Parses and validates extension messages. Anything unexpected is ignored, never executed.</summary>
public static class DownloadMessage
{
    public const int MaxMessageBytes = 64 * 1024;

    public static BrowserDownload? Parse(string connection, string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxMessageBytes)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || Str(r, "type") != "download"
                || !r.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number || !idEl.TryGetInt32(out var id) || id < 0)
            {
                return null;
            }

            var state = Str(r, "state") switch
            {
                "in_progress" => r.TryGetProperty("paused", out var p) && p.ValueKind == JsonValueKind.True ? DownloadState.Paused : DownloadState.InProgress,
                "complete" => DownloadState.Completed,
                "interrupted" => DownloadState.Interrupted,
                _ => (DownloadState?)null,
            };
            if (state is null)
            {
                return null;
            }

            var path = Str(r, "path");
            if (path is not null && (path.Length > 1024 || !System.IO.Path.IsPathFullyQualified(path)))
            {
                path = null;
            }

            var name = Clean(Str(r, "name")) ?? Clean(path is null ? null : System.IO.Path.GetFileName(path)) ?? "download";
            var browser = Clean(Str(r, "browser")) ?? "Browser";
            var total = Long(r, "total");
            var received = Math.Max(0, Long(r, "received"));
            var speed = r.TryGetProperty("speed", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetDouble(out var sp) && double.IsFinite(sp) && sp >= 0 ? sp : 0;
            TimeSpan? eta = r.TryGetProperty("eta", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out var et) && double.IsFinite(et) && et >= 0 && et < 864000
                ? TimeSpan.FromSeconds(et)
                : null;
            var canResume = r.TryGetProperty("canResume", out var cr) && cr.ValueKind == JsonValueKind.True;
            return new BrowserDownload($"{connection}:{id}", id, connection, browser, name, path, Math.Max(-1, total), received, speed, eta, state.Value, canResume);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Browser name of a hello message ({"type":"hello","browser":"Brave"}), or null.</summary>
    public static string? HelloBrowser(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > 4096)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            return r.ValueKind == JsonValueKind.Object && Str(r, "type") == "hello" ? Clean(Str(r, "browser")) ?? "Browser" : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Answer to the extension's hello, with the app version so the extension can show it.</summary>
    public static readonly string Welcome =
        $$"""{"type":"welcome","app":"{{typeof(DownloadMessage).Assembly.GetName().Version?.ToString(3) ?? "?"}}"}""";

    /// <summary>The only commands ever sent to the extension.</summary>
    public static string Command(string action, int nativeId) =>
        action is "pause" or "resume" or "cancel"
            ? JsonSerializer.Serialize(new { type = "command", action, id = nativeId })
            : throw new ArgumentOutOfRangeException(nameof(action));

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    private static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var t = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return t.Length == 0 ? null : t.Length > 200 ? t[..200] : t;
    }
}

/// <summary>
/// Browser downloads in the island (spec §31): "Descargando… 72% · 8.4 MB/s" with pause, continue, cancel and open.
/// Data comes from the optional extension through a local authenticated channel; commands are a fixed whitelist.
/// </summary>
public sealed class BrowserDownloadsModule : IIslandModule
{
    public const string ModuleId = "dynotch.browser";
    public const string ActivityPrefix = "dynotch.download.";
    public static readonly TimeSpan StartNoticeDuration = TimeSpan.FromSeconds(3);

    private readonly IBrowserIntegration _channel;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly ILogger _logger;
    private readonly Dictionary<string, BrowserDownload> _downloads = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _connections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _lastSeen = new(StringComparer.Ordinal);

    public BrowserDownloadsModule(IBrowserIntegration channel, IslandStateMachine states, SettingsService settings, ILogger<BrowserDownloadsModule>? logger = null)
    {
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => ModuleId;

    /// <summary>True once an extension has talked to Dynotch in this run.</summary>
    public bool ExtensionSeen { get; private set; }

    /// <summary>Browsers whose extension is connected right now (from their hello message).</summary>
    public IReadOnlyList<string> ConnectedBrowsers
    {
        get { lock (_gate) { return _connections.Values.Distinct().OrderBy(b => b, StringComparer.Ordinal).ToArray(); } }
    }

    /// <summary>Last time each browser's extension was connected in this run (for "last connection" feedback).</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> LastSeen
    {
        get { lock (_gate) { return new Dictionary<string, DateTimeOffset>(_lastSeen); } }
    }

    public IReadOnlyList<BrowserDownload> Downloads
    {
        get { lock (_gate) { return _downloads.Values.ToArray(); } }
    }

    public event EventHandler? Changed;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += OnMessage;
        _channel.Disconnected += OnDisconnected;
        await _channel.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived -= OnMessage;
        _channel.Disconnected -= OnDisconnected;
        await _channel.StopAsync().ConfigureAwait(false);
    }

    public Task PauseAsync(string key) => SendAsync(key, "pause");

    public Task ResumeAsync(string key) => SendAsync(key, "resume");

    public Task CancelAsync(string key) => SendAsync(key, "cancel");

    public BrowserDownload? Find(string key)
    {
        lock (_gate)
        {
            return _downloads.GetValueOrDefault(key);
        }
    }

    /// <summary>Handles one message (public for tests).</summary>
    public void Handle(string connection, string json)
    {
        ExtensionSeen = true;
        if (DownloadMessage.HelloBrowser(json) is { } hello)
        {
            lock (_gate)
            {
                _connections[connection] = hello;
                _lastSeen[hello] = DateTimeOffset.Now;
            }

            // Lets the extension show "connected" only when Dynotch really answers.
            _ = SendRawAsync(connection, DownloadMessage.Welcome);
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!_settings.Current.Browser.Enabled)
        {
            return;
        }

        var download = DownloadMessage.Parse(connection, json);
        if (download is null)
        {
            return; // hello/ping or invalid: ignored
        }

        bool announce;
        lock (_gate)
        {
            // "Completed" is news only for a download seen in progress in this run. When a browser starts it rechecks
            // its old downloads (does the file still exist?) and the extension reports each one again as complete.
            var previous = _downloads.GetValueOrDefault(download.Key);
            announce = download.State != DownloadState.Completed || previous is { State: not DownloadState.Completed };
            if (download.State == DownloadState.Interrupted)
            {
                _downloads.Remove(download.Key);
            }
            else if (download.State != DownloadState.Completed || previous is not null)
            {
                _downloads[download.Key] = download;
            }
        }

        if (!announce)
        {
            return;
        }

        Publish(download);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnMessage(object? sender, (string Connection, string Json) e)
    {
        try
        {
            Handle(e.Connection, e.Json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Browser message ignored.");
        }
    }

    private void OnDisconnected(object? sender, string connection)
    {
        List<BrowserDownload> gone;
        lock (_gate)
        {
            if (_connections.Remove(connection, out var browser))
            {
                _lastSeen[browser] = DateTimeOffset.Now;
            }

            gone = _downloads.Values.Where(d => d.Connection == connection && d.State != DownloadState.Completed).ToList();
            foreach (var d in gone)
            {
                _downloads.Remove(d.Key);
            }
        }

        foreach (var d in gone)
        {
            _states.Dismiss(ActivityPrefix + d.Key + ".start");
            _states.Dismiss(ActivityPrefix + d.Key);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task SendAsync(string key, string action)
    {
        var download = Find(key);
        if (download is null)
        {
            return;
        }

        try
        {
            await _channel.SendAsync(download.Connection, DownloadMessage.Command(action, download.NativeId)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Browser command {Action} could not be sent.", action);
        }
    }

    private async Task SendRawAsync(string connection, string json)
    {
        try
        {
            await _channel.SendAsync(connection, json).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Welcome could not be sent.");
        }
    }

    private void Publish(BrowserDownload d)
    {
        var id = ActivityPrefix + d.Key;
        switch (d.State)
        {
            case DownloadState.Interrupted:
                _states.Dismiss(id + ".start");
                _states.Dismiss(id);
                return;
            case DownloadState.Completed:
                _states.Dismiss(id + ".start");
                _states.Post(new IslandActivity
                {
                    Id = id,
                    Kind = IslandActivityKind.FileDrop,
                    Priority = IslandPriority.Normal,
                    Duration = TimeSpan.FromSeconds(8),
                    RequestsPeek = true,
                    Glyph = "",
                    Title = Loc.Get("Download_Completed"),
                    Subtitle = d.FileName,
                    Payload = new DownloadPayload(d),
                });
                return;
            default:
                // Starting: a short Normal notice (so it is seen even while music plays), then the progress lives
                // at Low priority: media and other activities keep the island; the download shows when nothing else does.
                var starting = !_states.IsActive(id);
                if (starting)
                {
                    _states.Post(new IslandActivity
                    {
                        Id = id + ".start",
                        Kind = IslandActivityKind.FileDrop,
                        Priority = IslandPriority.Normal,
                        Duration = StartNoticeDuration,
                        RequestsPeek = true,
                        Glyph = "",
                        Title = Loc.Get("Download_InProgress"),
                        Subtitle = d.FileName,
                        Payload = new DownloadPayload(d),
                    });
                }

                _states.Post(new IslandActivity
                {
                    Id = id,
                    Kind = IslandActivityKind.FileDrop,
                    Priority = IslandPriority.Low,
                    RequestsPeek = false,
                    Glyph = "",
                    Title = d.State == DownloadState.Paused ? Loc.Get("Download_Paused") : Loc.Get("Download_InProgress"),
                    Subtitle = Describe(d),
                    Payload = new DownloadPayload(d),
                });
                return;
        }
    }

    /// <summary>"72% · 8.4 MB/s · 0:12" (only the parts that are known).</summary>
    public static string Describe(BrowserDownload d)
    {
        var parts = new List<string>();
        if (d.TotalBytes > 0)
        {
            parts.Add($"{Math.Floor(d.Progress * 100):0}%");
        }
        else
        {
            parts.Add(ByteSize.Format(d.ReceivedBytes));
        }

        if (d.State == DownloadState.InProgress && d.BytesPerSecond > 0)
        {
            parts.Add(ByteSize.Format((long)d.BytesPerSecond) + "/s");
        }

        if (d.State == DownloadState.InProgress && d.Remaining is { } eta)
        {
            parts.Add(DurationFormatter.Format(eta));
        }

        return string.Join(" · ", parts);
    }
}
