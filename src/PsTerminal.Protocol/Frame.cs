using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PsTerminal.Protocol;

/// <summary>Один кадр протоколу.</summary>
public sealed class Frame
{
    public Frame(MessageType type, byte[] payload)
    {
        Type = type;
        Payload = payload;
    }

    public MessageType Type { get; }
    public byte[] Payload { get; }

    public static Frame Json<T>(MessageType type, T value) =>
        new(type, JsonSerializer.SerializeToUtf8Bytes(value, ProtocolJson.Options));

    public static Frame Text(MessageType type, string text) => new(type, Encoding.UTF8.GetBytes(text));

    public static Frame Empty(MessageType type) => new(type, Array.Empty<byte>());

    public static Frame Int32(MessageType type, int value)
    {
        var data = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(data, value);
        return new Frame(type, data);
    }

    public static Frame Resize(int columns, int rows)
    {
        var data = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(data, columns);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), rows);
        return new Frame(MessageType.Resize, data);
    }

    public T ReadJson<T>() =>
        JsonSerializer.Deserialize<T>(Payload, ProtocolJson.Options)
        ?? throw new InvalidDataException($"Порожнє повідомлення {Type}");

    public string ReadText() => Encoding.UTF8.GetString(Payload);

    public int ReadInt32() => Payload.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(Payload) : 0;

    public (int Columns, int Rows) ReadResize()
    {
        if (Payload.Length < 8) throw new InvalidDataException("Некоректний кадр Resize");
        return (BinaryPrimitives.ReadInt32LittleEndian(Payload),
                BinaryPrimitives.ReadInt32LittleEndian(Payload.AsSpan(4)));
    }
}

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };
}
