using System.Buffers.Binary;
using System.Text;

namespace Dynotch.Core.Browser;

/// <summary>
/// Native-messaging framing (also used on the local pipe): a 32-bit little-endian length followed by UTF-8 JSON.
/// Oversized or truncated frames end the stream.
/// </summary>
public static class MessageFraming
{
    public const int MaxFrameBytes = 1024 * 1024;

    /// <summary>Reads one message, or null at the end of the stream / on a protocol violation.</summary>
    public static async Task<string?> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var header = new byte[4];
        if (!await FillAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 0 || length > MaxFrameBytes)
        {
            return null;
        }

        var body = new byte[length];
        return await FillAsync(stream, body, cancellationToken).ConfigureAwait(false) ? Encoding.UTF8.GetString(body) : null;
    }

    public static async Task WriteAsync(Stream stream, string json, CancellationToken cancellationToken = default)
    {
        var body = Encoding.UTF8.GetBytes(json);
        if (body.Length > MaxFrameBytes)
        {
            throw new ArgumentException("Message too large.", nameof(json));
        }

        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> FillAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (n == 0)
            {
                return false;
            }

            read += n;
        }

        return true;
    }
}

/// <summary>Names shared by the app, the native host and the extensions.</summary>
public static class BrowserBridge
{
    /// <summary>Native messaging host name (registered under each browser's NativeMessagingHosts key).</summary>
    public const string HostName = "com.dynotch.browser";

    /// <summary>Firefox add-on id.</summary>
    public const string FirefoxExtensionId = "dynotch@dynotch.app";

    /// <summary>Per-user pipe name (the pipe is also created with CurrentUserOnly).</summary>
    public static string PipeName(string userSid) => "Dynotch.Browser." + userSid;
}
