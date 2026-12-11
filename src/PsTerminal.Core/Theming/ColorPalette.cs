using PsTerminal.Core.Terminal;

namespace PsTerminal.Core.Theming;

/// <summary>Продукт абстрактної фабрики №1: палітра терміналу (16 ANSI-кольорів + основні кольори).</summary>
public sealed class ColorPalette
{
    private readonly RgbColor[] _table = new RgbColor[256];

    public ColorPalette(IReadOnlyList<RgbColor> ansi16, RgbColor foreground, RgbColor background, RgbColor cursor, RgbColor selection)
    {
        if (ansi16.Count != 16) throw new ArgumentException("Потрібно рівно 16 кольорів", nameof(ansi16));
        for (int i = 0; i < 16; i++) _table[i] = ansi16[i];
        // 6×6×6 куб і відтінки сірого — стандартна 256-кольорова палітра xterm.
        int[] levels = [0, 95, 135, 175, 215, 255];
        for (int i = 16; i < 232; i++)
        {
            int n = i - 16;
            _table[i] = new RgbColor((byte)levels[n / 36], (byte)levels[n / 6 % 6], (byte)levels[n % 6]);
        }
        for (int i = 232; i < 256; i++)
        {
            byte v = (byte)(8 + (i - 232) * 10);
            _table[i] = new RgbColor(v, v, v);
        }
        Foreground = foreground;
        Background = background;
        Cursor = cursor;
        Selection = selection;
    }

    public RgbColor Foreground { get; }
    public RgbColor Background { get; }
    public RgbColor Cursor { get; }
    public RgbColor Selection { get; }
    public IReadOnlyList<RgbColor> Ansi => _table.Take(16).ToArray();

    public RgbColor this[int index] => _table[index & 0xFF];

    /// <summary>Перетворює колір клітинки на RGB.</summary>
    public RgbColor Resolve(TermColor color, bool foreground) => color.Kind switch
    {
        ColorKind.Indexed => _table[color.Index],
        ColorKind.Rgb => new RgbColor(color.R, color.G, color.B),
        _ => foreground ? Foreground : Background,
    };

    /// <summary>Копія з іншими основними кольорами (користувацькі налаштування).</summary>
    public ColorPalette With(RgbColor? foreground = null, RgbColor? background = null, RgbColor? cursor = null, RgbColor? selection = null) =>
        new(Ansi, foreground ?? Foreground, background ?? Background, cursor ?? Cursor, selection ?? Selection);
}
