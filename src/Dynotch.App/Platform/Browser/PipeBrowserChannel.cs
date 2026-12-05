using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.Principal;
using Dynotch.Core.Browser;
using Microsoft.Extensions.Logging;

namespace Dynotch.App.Platform.Browser;

/// <summary>
/// Local channel to the native messaging host(s): a named pipe that only the current Windows user can open
/// (<see cref="PipeOptions.CurrentUserOnly"/>, which also rejects remote clients). One connection per browser.
/// </summary>
internal sealed class PipeBrowserChannel(ILogger<PipeBrowserChannel> log) : IBrowserIntegration
{
    private const int MaxConnections = 8;
    private readonly ConcurrentDictionary<string, (NamedPipeServerStream Pipe, SemaphoreSlim Lock)> _connections = new();
    private CancellationTokenSource? _cts;

    public event EventHandler<(string Connection, string Json)>? MessageReceived;

    public event EventHandler<string>? Disconnected;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        _cts = new CancellationTokenSource();
        var name = BrowserBridge.PipeName(WindowsIdentity.GetCurrent().User?.Value ?? "unknown");
        _ = Task.Run(() => AcceptLoopAsync(name, _cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _cts?.Cancel();
        foreach (var (pipe, _) in _connections.Values)
        {
            pipe.Dispose();
        }

        _connections.Clear();
        return Task.CompletedTask;
    }

    public async Task SendAsync(string connection, string json, CancellationToken cancellationToken = default)
    {
        if (!_connections.TryGetValue(connection, out var c))
        {
            return;
        }

        await c.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await MessageFraming.WriteAsync(c.Pipe, json, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            c.Lock.Release();
        }
    }

    private async Task AcceptLoopAsync(string name, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(name, PipeDirection.InOut, MaxConnections, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                var id = Guid.NewGuid().ToString("N")[..8];
                _connections[id] = (pipe, new SemaphoreSlim(1, 1));
                log.LogInformation("Browser extension connected ({Id}).", id);
                _ = Task.Run(() => ReadLoopAsync(id, pipe, ct), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                return;
            }
            catch (IOException ex)
            {
                // All instances busy or the name is taken: wait and retry.
                pipe?.Dispose();
                log.LogDebug(ex, "Browser pipe not available.");
                await Task.Delay(2000, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                pipe?.Dispose();
                log.LogWarning(ex, "Browser pipe failed.");
                await Task.Delay(5000, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task ReadLoopAsync(string id, NamedPipeServerStream pipe, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var message = await MessageFraming.ReadAsync(pipe, ct).ConfigureAwait(false);
                if (message is null)
                {
                    break;
                }

                MessageReceived?.Invoke(this, (id, message));
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            _connections.TryRemove(id, out _);
            pipe.Dispose();
            log.LogInformation("Browser extension disconnected ({Id}).", id);
            Disconnected?.Invoke(this, id);
        }
    }
}
