namespace PsTerminal.Core.Terminal;

[Flags]
public enum CellFlags : ushort
{
    None = 0,
    Bold = 1 << 0,
    Dim = 1 << 1,
    Italic = 1 << 2,
    Underline = 1 << 3,
    DoubleUnderline = 1 << 4,
    Blink = 1 << 5,
    Inverse = 1 << 6,
    Hidden = 1 << 7,
    Strikethrough = 1 << 8,
    Overline = 1 << 9,

    /// <summary>Перша половина широкого (двоклітинкового) символу.</summary>
    WideLeading = 1 << 12,
    /// <summary>Друга половина широкого символу (не малюється окремо).</summary>
    WideTrailing = 1 << 13,

    StyleMask = 0x0FFF,
}

/// <summary>Одна клітинка екрана.</summary>
public struct Cell
{
    public int Rune;
    public TermColor Foreground;
    public TermColor Background;
    public CellFlags Flags;

    public static readonly Cell Empty = new() { Rune = ' ' };

    public static Cell Blank(TermColor background) => new() { Rune = ' ', Background = background };

    public readonly bool IsBlank =>
        (Rune == ' ' || Rune == 0) && Background.IsDefault &&
        (Flags & (CellFlags.Inverse | CellFlags.Underline | CellFlags.DoubleUnderline | CellFlags.Strikethrough | CellFlags.Overline)) == 0;
}

/// <summary>Поточні атрибути тексту (SGR).</summary>
public struct TextStyle
{
    public TermColor Foreground;
    public TermColor Background;
    public CellFlags Flags;

    public static TextStyle Default => default;
}
