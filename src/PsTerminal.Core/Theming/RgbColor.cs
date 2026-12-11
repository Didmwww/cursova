using System.Globalization;

namespace PsTerminal.Core.Theming;

/// <summary>Колір RGB, незалежний від UI-бібліотеки.</summary>
public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public static RgbColor Parse(string hex)
    {
        if (!TryParse(hex, out var c)) throw new FormatException($"Некоректний колір: {hex}");
        return c;
    }

    public static bool TryParse(string? hex, out RgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var s = hex.Trim().TrimStart('#');
        if (s.Length == 3) s = string.Concat(s.Select(ch => new string(ch, 2)));
        if (s.Length == 8) s = s[2..]; // #AARRGGBB → RRGGBB
        if (s.Length != 6 || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
            return false;
        color = new RgbColor((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>Відносна яскравість 0..1 (для вибору контрастного кольору).</summary>
    public double Luminance => (0.2126 * R + 0.7152 * G + 0.0722 * B) / 255.0;

    public RgbColor Blend(RgbColor other, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return new RgbColor(
            (byte)Math.Round(R + (other.R - R) * amount),
            (byte)Math.Round(G + (other.G - G) * amount),
            (byte)Math.Round(B + (other.B - B) * amount));
    }

    public override string ToString() => ToHex();
}
