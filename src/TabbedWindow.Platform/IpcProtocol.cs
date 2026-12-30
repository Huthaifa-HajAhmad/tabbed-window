using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TabbedWindow.Core;

namespace TabbedWindow.Platform;

internal sealed class IntPtrJsonConverter : JsonConverter<nint>
{
    public override nint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        (nint)reader.GetInt64();

    public override void Write(Utf8JsonWriter writer, nint value, JsonSerializerOptions options) =>
        writer.WriteNumberValue((long)value);
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    Converters =
    [
        typeof(IntPtrJsonConverter),
        typeof(JsonStringEnumConverter<InactiveWindowMode>),
        typeof(JsonStringEnumConverter<BackdropTier>),
        typeof(JsonStringEnumConverter<GroupingModifier>),
        typeof(JsonStringEnumConverter<TabStripStyle>),
        typeof(JsonStringEnumConverter<ColorTheme>),
        typeof(JsonStringEnumConverter<ColorMode>),
        typeof(JsonStringEnumConverter<CloseButtonVisibility>),
        typeof(JsonStringEnumConverter<GroupDisplayMode>),
        typeof(JsonStringEnumConverter<WorkspaceRestoreEntryStatus>),
        typeof(JsonStringEnumConverter<UpdateCheckPolicy>),
        typeof(JsonStringEnumConverter<ActivityKind>)
    ])]
[JsonSerializable(typeof(IpcRequest))]
[JsonSerializable(typeof(IpcResponse))]
internal sealed partial class IpcJsonContext : JsonSerializerContext;

/// <summary>
/// Per-user local named pipe naming and length-prefixed framing helpers (AOT-safe).
/// Each message uses a 4-byte little-endian length prefix followed by UTF-8 JSON.
/// </summary>
public static class AgentIpcProtocol
{
    public const int MaxFrameBytes = 262_144;

    public static string GetDefaultPipeName()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        string sid = identity.User?.Value ?? Environment.UserName;
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sid));
        return $"TabbedWindow.Ipc.v1.{Convert.ToHexStringLower(hash.AsSpan(0, 8))}";
    }

    public static async Task WriteFrameAsync(Stream stream, byte[] payload, CancellationToken ct)
    {
        if (payload.Length is <= 0 or > MaxFrameBytes)
        {
            throw new InvalidDataException($"IPC frame size {payload.Length} is out of bounds.");
        }

        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<byte[]?> ReadFrameAsync(Stream stream, CancellationToken ct)
    {
        byte[] header = new byte[4];
        if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false))
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxFrameBytes)
        {
            return null;
        }

        byte[] payload = new byte[length];
        return await ReadExactAsync(stream, payload, ct).ConfigureAwait(false) ? payload : null;
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }
}
