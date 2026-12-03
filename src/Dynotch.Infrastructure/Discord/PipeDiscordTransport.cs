using System.IO.Pipes;
using Dynotch.Core.Discord;

namespace Dynotch.Infrastructure.Discord;

/// <summary>
/// Connects to the Discord desktop client's IPC pipe (Windows: <c>\?\pipe\discord-ipc-{n}</c>). The index range is not
/// documented; like other RPC clients we try 0–9 and use the first that answers.
/// </summary>
public sealed class PipeDiscordTransport : IDiscordTransport
{
    public async Task<Stream?> ConnectAsync(CancellationToken cancellationToken)
    {
        for (var n = 0; n < 10; n++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{n}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(150, cancellationToken).ConfigureAwait(false);
                return pipe;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
            }
        }

        return null;
    }
}
