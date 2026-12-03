using System.IO.Pipes;
using System.Security.Principal;
using Dynotch.Core.Browser;

// Relays messages between the browser extension (native messaging over stdin/stdout) and Dynotch (named pipe).
// It never interprets or executes anything: it only moves framed JSON, and only to the current user's pipe.
var pipeName = BrowserBridge.PipeName(WindowsIdentity.GetCurrent().User?.Value ?? "unknown");
Diag.Write($"start (caller: {(args.Length > 0 ? args[0] : "?")})");
using var stdin = Console.OpenStandardInput();
using var stdout = Console.OpenStandardOutput();
using var cts = new CancellationTokenSource();
var stdoutLock = new SemaphoreSlim(1, 1);
NamedPipeClientStream? pipe = null;
var pipeLock = new SemaphoreSlim(1, 1);
var pending = new Queue<string>(); // messages kept while Dynotch is not connected (bounded)
const int MaxPending = 100;

// Browser → app. Ends when the browser closes the port (stdin EOF): then the host exits.
var fromBrowser = Task.Run(async () =>
{
    while (!cts.IsCancellationRequested)
    {
        var message = await MessageFraming.ReadAsync(stdin, cts.Token);
        if (message is null)
        {
            break;
        }

        await pipeLock.WaitAsync(cts.Token);
        try
        {
            if (pipe is { IsConnected: true })
            {
                await MessageFraming.WriteAsync(pipe, message, cts.Token);
            }
            else
            {
                if (pending.Count == MaxPending)
                {
                    pending.Dequeue();
                }

                pending.Enqueue(message);
            }
        }
        catch (IOException)
        {
            pipe?.Dispose();
            pipe = null; // app closed: messages are dropped until it is back
        }
        finally
        {
            pipeLock.Release();
        }
    }

    cts.Cancel();
});

// App → browser, reconnecting while Dynotch is not running.
var fromApp = Task.Run(async () =>
{
    while (!cts.IsCancellationRequested)
    {
        try
        {
            var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await client.ConnectAsync(2000, cts.Token);
            Diag.Write("connected to Dynotch");
            await pipeLock.WaitAsync(cts.Token);
            try
            {
                pipe = client;
                while (pending.Count > 0)
                {
                    await MessageFraming.WriteAsync(client, pending.Dequeue(), cts.Token);
                }
            }
            finally
            {
                pipeLock.Release();
            }

            while (!cts.IsCancellationRequested)
            {
                var message = await MessageFraming.ReadAsync(client, cts.Token);
                if (message is null)
                {
                    break;
                }

                await stdoutLock.WaitAsync(cts.Token);
                try
                {
                    await MessageFraming.WriteAsync(stdout, message, cts.Token);
                }
                finally
                {
                    stdoutLock.Release();
                }
            }
        }
        catch (TimeoutException)
        {
            Diag.Write("Dynotch is not running; retrying");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
            Diag.Write("pipe owned by another user: refused"); // never talk to it
        }
        catch (OperationCanceledException)
        {
            break;
        }

        await pipeLock.WaitAsync();
        pipe?.Dispose();
        pipe = null;
        pipeLock.Release();
        try
        {
            await Task.Delay(3000, cts.Token);
        }
        catch (OperationCanceledException)
        {
            break;
        }
    }
});

await fromBrowser;
cts.Cancel();
try
{
    await fromApp;
}
catch (OperationCanceledException)
{
}

pipe?.Dispose();
Diag.Write("exit (browser closed the connection)");

/// <summary>
/// Small diagnostics log (%LOCALAPPDATA%\Dynotch\logs\browserhost.log): only start, connection and exit events,
/// never message contents. Kept under 256 KB.
/// </summary>
internal static class Diag
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dynotch", "logs", "browserhost.log");

    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 256 * 1024)
            {
                File.Delete(LogPath);
            }

            File.AppendAllText(LogPath, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{Environment.ProcessId}] {message}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Diagnostics must never break the bridge.
        }
    }
}
