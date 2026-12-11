namespace PsTerminal.Core.Terminal;

public enum ColorKind : byte
{
    Default = 0,
    Indexed = 1,
    Rgb = 2,
}

/// <summary>Колір клітинки: «за замовчуванням», індекс палітри (0–255) або 24-бітний RGB. Займає 4 байти.</summary>
public readonly struct TermColor : IEquatable<TermColor>
{
    private readonly uint _value;

    private TermColor(uint value) => _value = value;

    public static TermColor Default => default;
    public static TermColor FromIndex(int index) => new(0x0100_0000u | (uint)(index & 0xFF));
    public static TermColor FromRgb(byte r, byte g, byte b) => new(0x0200_0000u | ((uint)r << 16) | ((uint)g << 8) | b);

    public ColorKind Kind => (ColorKind)(_value >> 24);
    public bool IsDefault => _value == 0;
    public int Index => (int)(_value & 0xFF);
    public byte R => (byte)(_value >> 16);
    public byte G => (byte)(_value >> 8);
    public byte B => (byte)_value;

    public bool Equals(TermColor other) => _value == other._value;
    public override bool Equals(object? obj) => obj is TermColor c && Equals(c);
    public override int GetHashCode() => (int)_value;
    public static bool operator ==(TermColor a, TermColor b) => a._value == b._value;
    public static bool operator !=(TermColor a, TermColor b) => a._value != b._value;

    public override string ToString() => Kind switch
    {
        ColorKind.Default => "default",
        ColorKind.Indexed => $"idx{Index}",
        _ => $"#{R:X2}{G:X2}{B:X2}",
    };
}
