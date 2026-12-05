using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Dynotch.Core.Transfer;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Infrastructure.Transfer;

/// <summary>
/// Minimal HTTP/1.1 server for one phone ↔ PC session on the local network (no cloud, no account).
/// </summary>
/// <remarks>
/// Every route lives under <c>/s/{token}/</c> (128-bit secret from the QR code); <c>/</c> only offers the 6-digit code
/// form, which locks after a few wrong attempts. One request per connection, bounded headers, timeouts, uploads
/// streamed to a <c>.partial</c> file and only after the user confirmed them on the PC. Received files are never opened
/// or executed.
/// </remarks>
public sealed class LocalTransferServer(ILogger<LocalTransferServer>? logger = null) : IPhoneTransferProvider, IAsyncDisposable
{
    private const int MaxHeaderBytes = 16 * 1024;
    private static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan BodyIdleTimeout = TimeSpan.FromSeconds(60);

    private readonly ILogger _log = (ILogger?)logger ?? NullLogger.Instance;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private TransferSession? _session;

    /// <summary>Address the server binds to; null = auto-detect the LAN address. Tests use loopback.</summary>
    public IPAddress? BindAddress { get; init; }

    /// <summary>Texts of the phone page (localized by the caller).</summary>
    public TransferPageText Text { get; init; } = TransferPageText.English;

    public Task StartAsync(TransferSession session, int port, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (_listener is not null)
        {
            throw new InvalidOperationException("Already running.");
        }

        var address = BindAddress ?? FindLanAddress() ?? throw new InvalidOperationException("No local network connection.");
        var listener = new TcpListener(address, Math.Clamp(port, 0, 65535));
        listener.Start(backlog: 16);
        var bound = (IPEndPoint)listener.LocalEndpoint;
        var host = bound.Address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{bound.Address}]" : bound.Address.ToString();
        session.CodeUrl = new Uri($"http://{host}:{bound.Port}/");
        session.Url = new Uri($"http://{host}:{bound.Port}/s/{session.Token}/");

        _session = session;
        _listener = listener;
        _cts = new CancellationTokenSource();
        _ = AcceptLoopAsync(listener, _cts.Token);
        _log.LogInformation("Transfer server listening on port {Port}.", bound.Port);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        _cts?.Cancel();
        _listener?.Stop();
        _listener = null;
        _session = null;
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    /// <summary>IPv4 of an up, non-virtual interface with a default gateway (the Wi-Fi/Ethernet the phone shares).</summary>
    public static IPAddress? FindLanAddress()
    {
        var candidates = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                        && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                        && !n.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase))
            .Select(n => (Nic: n, Props: n.GetIPProperties()))
            .Where(x => x.Props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .OrderBy(x => x.Nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1)
            .SelectMany(x => x.Props.UnicastAddresses)
            .Select(u => u.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal));
        return candidates.FirstOrDefault();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                return;
            }

            _ = HandleAsync(client, ct);
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                var remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
                using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                headerCts.CancelAfter(HeaderTimeout);
                var request = await HttpRequestHead.ReadAsync(stream, MaxHeaderBytes, headerCts.Token).ConfigureAwait(false);
                if (request is null)
                {
                    await RespondAsync(stream, 400, "text/plain", "Bad request", ct).ConfigureAwait(false);
                    return;
                }

                await RouteAsync(request, stream, remote, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException)
            {
                // Client went away or timed out: nothing to do.
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Transfer request failed.");
            }
        }
    }

    private async Task RouteAsync(HttpRequestHead request, NetworkStream stream, string remote, CancellationToken ct)
    {
        var session = _session;
        if (session is null || !session.IsActive)
        {
            await RespondAsync(stream, 410, "text/html; charset=utf-8", TransferPage.Message(Text, Text.Expired), ct).ConfigureAwait(false);
            return;
        }

        var segments = request.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);

        // "/" and "/code": the 6-digit code alternative.
        if (segments.Length == 0 || segments[0] == "code")
        {
            await HandleCodeAsync(request, stream, session, ct).ConfigureAwait(false);
            return;
        }

        if (segments.Length < 2 || segments[0] != "s" || !session.IsValidToken(segments[1]))
        {
            await RespondAsync(stream, 404, "text/plain", "Not found", ct).ConfigureAwait(false);
            return;
        }

        session.NoteDevice(remote, request.Headers.TryGetValue("user-agent", out var agent) ? agent : null);
        var rest = segments.Skip(2).ToArray();
        switch (request.Method, rest)
        {
            case ("GET", []):
                await RespondAsync(stream, 200, "text/html; charset=utf-8", TransferPage.Session(Text, session.MaxBytes), ct).ConfigureAwait(false);
                return;
            case ("GET", ["api", "files"]):
                var list = session.Offered.Select(o => new { id = o.Id, name = o.Name, size = o.SizeBytes });
                await RespondAsync(stream, 200, "application/json", JsonSerializer.Serialize(list), ct).ConfigureAwait(false);
                return;
            case ("GET", ["api", "files", var id]):
                await SendFileAsync(stream, session, id, ct).ConfigureAwait(false);
                return;
            case ("PUT", ["api", "upload"]):
                await ReceiveFileAsync(request, stream, session, remote, ct).ConfigureAwait(false);
                return;
            default:
                await RespondAsync(stream, 404, "text/plain", "Not found", ct).ConfigureAwait(false);
                return;
        }
    }

    private async Task HandleCodeAsync(HttpRequestHead request, NetworkStream stream, TransferSession session, CancellationToken ct)
    {
        if (request.Method == "GET")
        {
            await RespondAsync(stream, 200, "text/html; charset=utf-8", TransferPage.Code(Text, error: false, locked: session.IsCodeLocked), ct).ConfigureAwait(false);
            return;
        }

        if (request.Method == "POST" && request.ContentLength is > 0 and <= 256)
        {
            var body = await ReadSmallBodyAsync(stream, request.Leftover, (int)request.ContentLength.Value, ct).ConfigureAwait(false);
            var code = HttpRequestHead.ParseForm(body).GetValueOrDefault("code");
            if (session.TryCode(code))
            {
                await WriteHeadAsync(stream, 303, null, 0, ct, ("Location", $"/s/{session.Token}/")).ConfigureAwait(false);
                return;
            }

            await RespondAsync(stream, 403, "text/html; charset=utf-8", TransferPage.Code(Text, error: true, locked: session.IsCodeLocked), ct).ConfigureAwait(false);
            return;
        }

        await RespondAsync(stream, 405, "text/plain", "Method not allowed", ct).ConfigureAwait(false);
    }

    private async Task SendFileAsync(NetworkStream stream, TransferSession session, string id, CancellationToken ct)
    {
        var offer = session.FindOffer(id);
        if (offer is null || !File.Exists(offer.Path))
        {
            await RespondAsync(stream, 404, "text/plain", "Not found", ct).ConfigureAwait(false);
            return;
        }

        await using var file = new FileStream(offer.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
        var ascii = new string(offer.Name.Select(c => c is >= ' ' and < (char)127 and not '"' and not '\\' ? c : '_').ToArray());
        var disposition = $"attachment; filename=\"{ascii}\"; filename*=UTF-8''{Uri.EscapeDataString(offer.Name)}";
        await WriteHeadAsync(stream, 200, "application/octet-stream", file.Length, ct, ("Content-Disposition", disposition)).ConfigureAwait(false);
        await file.CopyToAsync(stream, 81920, ct).ConfigureAwait(false);
        session.Record(new TransferRecord(TransferDirection.Sent, offer.Name, file.Length, null, DateTimeOffset.UtcNow));
    }

    private async Task ReceiveFileAsync(HttpRequestHead request, NetworkStream stream, TransferSession session, string remote, CancellationToken ct)
    {
        if (request.ContentLength is not { } length)
        {
            await RespondJsonAsync(stream, 411, "length", ct).ConfigureAwait(false);
            return;
        }

        if (length <= 0 || length > session.MaxBytes)
        {
            await RespondJsonAsync(stream, 413, "too_large", ct).ConfigureAwait(false);
            return;
        }

        var name = TransferSecurity.SafeFileName(request.Query.GetValueOrDefault("name"));
        var incoming = new IncomingFile(Guid.NewGuid().ToString("N"), name, length, remote);

        // Ask the user on the PC before reading a single byte of the body.
        var accepted = false;
        if (session.ConfirmAsync is { } confirm)
        {
            using var confirmCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            confirmCts.CancelAfter(ConfirmTimeout);
            try
            {
                accepted = await confirm(incoming, confirmCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                accepted = false; // nobody answered in time
            }
        }

        if (!accepted || !session.IsActive)
        {
            await RespondJsonAsync(stream, 403, "rejected", ct).ConfigureAwait(false);
            return;
        }

        Directory.CreateDirectory(session.DestinationFolder);
        var target = TransferSecurity.UniquePath(session.DestinationFolder, name, File.Exists);
        var partial = target + ".partial";
        try
        {
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                if (request.Leftover.Length > 0)
                {
                    var first = (int)Math.Min(request.Leftover.Length, length);
                    await file.WriteAsync(request.Leftover.AsMemory(0, first), ct).ConfigureAwait(false);
                }

                var remaining = length - Math.Min(request.Leftover.Length, length);
                var buffer = new byte[81920];
                while (remaining > 0)
                {
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    idle.CancelAfter(BodyIdleTimeout);
                    var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), idle.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        throw new IOException("Upload interrupted.");
                    }

                    await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    remaining -= read;
                }
            }

            target = TransferSecurity.UniquePath(session.DestinationFolder, Path.GetFileName(target), File.Exists);
            File.Move(partial, target);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }

        session.Record(new TransferRecord(TransferDirection.Received, Path.GetFileName(target), length, target, DateTimeOffset.UtcNow));
        await RespondJsonAsync(stream, 200, "ok", ct).ConfigureAwait(false);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort
        }
    }

    /// <summary>Reads a small body; the bytes that arrived together with the headers come first.</summary>
    private static async Task<string> ReadSmallBodyAsync(NetworkStream stream, byte[] leftover, int length, CancellationToken ct)
    {
        var buffer = new byte[length];
        var read = Math.Min(leftover.Length, length);
        Array.Copy(leftover, buffer, read);
        while (read < length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0)
            {
                break;
            }

            read += n;
        }

        return Encoding.UTF8.GetString(buffer, 0, read);
    }

    private static Task RespondJsonAsync(NetworkStream stream, int status, string result, CancellationToken ct) =>
        RespondAsync(stream, status, "application/json", JsonSerializer.Serialize(new { result }), ct);

    private static async Task RespondAsync(NetworkStream stream, int status, string contentType, string body, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        await WriteHeadAsync(stream, status, contentType, bytes.Length, ct).ConfigureAwait(false);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
    }

    private static async Task WriteHeadAsync(NetworkStream stream, int status, string? contentType, long length, CancellationToken ct,
        params (string Name, string Value)[] extra)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {status} {Reason(status)}\r\n");
        if (contentType is not null)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Content-Type: {contentType}\r\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"Content-Length: {length}\r\n");
        sb.Append("Connection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n");
        sb.Append("Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; form-action 'self'\r\n");
        foreach (var (name, value) in extra)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{name}: {value}\r\n");
        }

        sb.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct).ConfigureAwait(false);
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK",
        303 => "See Other",
        400 => "Bad Request",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        410 => "Gone",
        411 => "Length Required",
        413 => "Payload Too Large",
        _ => "Error",
    };
}
