using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dynotch.Core.Discord;

/// <summary>Opcodes of Discord's local RPC transport (docs.discord.com, "RPC").</summary>
public enum DiscordOpcode
{
    Handshake = 0,
    Frame = 1,
    Close = 2,
    Ping = 3,
    Pong = 4,
}

/// <summary>
/// IPC framing: 4-byte opcode + 4-byte payload length (little-endian, as in the documented example) + UTF-8 JSON.
/// </summary>
public static class DiscordFraming
{
    public const int MaxPayload = 1024 * 1024;

    public static async Task WriteAsync(Stream stream, DiscordOpcode opcode, string json, CancellationToken ct = default)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, (int)opcode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), body.Length);
        body.CopyTo(frame, 8);
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Reads one frame; null at the end of the stream or on a malformed frame.</summary>
    public static async Task<(DiscordOpcode Opcode, string Json)?> ReadAsync(Stream stream, CancellationToken ct = default)
    {
        var header = new byte[8];
        if (!await FillAsync(stream, header, ct).ConfigureAwait(false))
        {
            return null;
        }

        var opcode = BinaryPrimitives.ReadInt32LittleEndian(header);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        if (opcode is < 0 or > 4 || length is < 0 or > MaxPayload)
        {
            return null;
        }

        var body = new byte[length];
        return await FillAsync(stream, body, ct).ConfigureAwait(false) ? ((DiscordOpcode)opcode, Encoding.UTF8.GetString(body)) : null;
    }

    private static async Task<bool> FillAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return false;
            }

            read += n;
        }

        return true;
    }

    public static string Handshake(string clientId) => JsonSerializer.Serialize(new { v = 1, client_id = clientId });

    /// <summary>A command frame: {"cmd","args","nonce"} (and "evt" for SUBSCRIBE).</summary>
    public static string Command(string cmd, object? args, string nonce, string? evt = null)
    {
        var o = new JsonObject { ["cmd"] = cmd, ["nonce"] = nonce, ["args"] = args is null ? new JsonObject() : JsonSerializer.SerializeToNode(args) };
        if (evt is not null)
        {
            o["evt"] = evt;
        }

        return o.ToJsonString();
    }
}

/// <summary>A participant of the voice channel.</summary>
public sealed record DiscordMember(string Id, string Name, string? AvatarHash, bool Muted, bool Deafened, bool Speaking);

/// <summary>What the island shows about Discord.</summary>
public sealed record DiscordVoiceSnapshot(
    string ChannelId,
    string ChannelName,
    string? GuildName,
    IReadOnlyList<DiscordMember> Members,
    bool SelfMute,
    bool SelfDeaf)
{
    /// <summary>Names of the others who are talking (or just stopped), in the order they started.</summary>
    public IReadOnlyList<string> Talking { get; init; } = [];

    /// <summary>The user is talking.</summary>
    public bool SelfTalking { get; init; }

    /// <summary>One line for the resting island: who is talking, or the channel while nobody is.</summary>
    public string Headline => Talking.Count switch
    {
        0 => ChannelName,
        <= 2 => string.Join(", ", Talking),
        _ => $"{Talking[0]}, {Talking[1]} +{Talking.Count - 2}",
    };
}

/// <summary>Pure parsing of Discord RPC payloads (validated, never throws).</summary>
public static class DiscordPayload
{
    public static JsonNode? Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string? Str(JsonNode? node, string name) =>
        node is JsonObject o && o.TryGetPropertyValue(name, out var v) && v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : null;

    public static bool Bool(JsonNode? node, string name) =>
        node is JsonObject o && o.TryGetPropertyValue(name, out var v) && v is JsonValue jv && jv.TryGetValue<bool>(out var b) && b;

    /// <summary>Member from a voice state object (GET_CHANNEL voice_states[] or VOICE_STATE_* data).</summary>
    public static DiscordMember? Member(JsonNode? voiceState, ISet<string>? speaking = null)
    {
        var user = voiceState?["user"];
        var id = Str(user, "id");
        if (id is null)
        {
            return null;
        }

        var state = voiceState?["voice_state"];
        var name = Str(voiceState, "nick") ?? Str(user, "global_name") ?? Str(user, "username") ?? id;
        return new DiscordMember(
            id,
            name.Length > 64 ? name[..64] : name,
            Str(user, "avatar"),
            Bool(state, "mute") || Bool(state, "self_mute") || Bool(state, "suppress"),
            Bool(state, "deaf") || Bool(state, "self_deaf"),
            speaking?.Contains(id) == true);
    }

    /// <summary>Channel from a GET_CHANNEL / GET_SELECTED_VOICE_CHANNEL response (null data = not in a call).</summary>
    public static (string Id, string Name, string? GuildId, List<DiscordMember> Members)? Channel(JsonNode? data)
    {
        var id = Str(data, "id");
        if (id is null)
        {
            return null;
        }

        var members = new List<DiscordMember>();
        if (data?["voice_states"] is JsonArray states)
        {
            members.AddRange(states.Select(s => Member(s)).OfType<DiscordMember>());
        }

        return (id, Str(data, "name") ?? "Voice", Str(data, "guild_id"), members);
    }
}
