using System.Buffers.Binary;

namespace PsTerminal.Protocol;

/// <summary>Кодування/декодування кадрів у потоці (named pipe).</summary>
public static class FrameCodec
{
    public const int HeaderSize = 5;
    public const int MaxPayload = 16 * 1024 * 1024;

    public static async ValueTask WriteAsync(Stream stream, Frame frame, CancellationToken ct = default)
    {
        var buffer = new byte[HeaderSize + frame.Payload.Length];
        buffer[0] = (byte)frame.Type;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1), frame.Payload.Length);
        frame.Payload.CopyTo(buffer, HeaderSize);
        await stream.WriteAsync(buffer, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Читає наступний кадр або повертає null, якщо з'єднання закрито.</summary>
    public static async ValueTask<Frame?> ReadAsync(Stream stream, CancellationToken ct = default)
    {
        var header = new byte[HeaderSize];
        if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false))
            return null;

        var type = (MessageType)header[0];
        int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
        if (length < 0 || length > MaxPayload)
            throw new InvalidDataException($"Некоректна довжина кадру: {length}");

        var payload = length == 0 ? Array.Empty<byte>() : new byte[length];
        if (length > 0 && !await ReadExactAsync(stream, payload, ct).ConfigureAwait(false))
            return null;
        return new Frame(type, payload);
    }

    private static async ValueTask<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(offset), ct).ConfigureAwait(false);
            if (n == 0) return false;
            offset += n;
        }
        return true;
    }
}
