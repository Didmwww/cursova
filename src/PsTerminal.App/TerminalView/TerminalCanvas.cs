using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PsTerminal.App.Strategies;
using PsTerminal.Core.Terminal;
using PsTerminal.Core.Theming;
using PsTerminal.App.Rendering;

namespace PsTerminal.App.TerminalView;

/// <summary>Діапазон виділення (нормалізований: Start ≤ End, кінцева клітинка включно).</summary>
public readonly record struct SelectionSpan(BufferPoint Start, BufferPoint End, bool Block);

/// <summary>
/// Поверхня, на якій малюється сітка символів терміналу. Знімає «знімок» видимих рядків
/// емулятора під блокуванням і малює фон, виділення, текст (GlyphRun по клітинках), декорації та курсор.
/// </summary>
public sealed class TerminalCanvas : FrameworkElement
{
    private const CellFlags DecorationFlags = CellFlags.Underline | CellFlags.DoubleUnderline | CellFlags.Strikethrough | CellFlags.Overline;

    private readonly Dictionary<uint, SolidColorBrush> _brushes = new();
    private readonly Dictionary<(int Rune, int Face, uint Color), FormattedText> _fallbackCache = new();
    private Cell[][] _rows = [];
    private uint[] _fg = [];
    private uint[] _bg = [];
    private bool[] _bgDefault = [];
    private TerminalFont? _font;

    public TerminalCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Auto);
    }

    public TerminalEmulator? Emulator { get; set; }

    public TerminalFont? Font
    {
        get => _font;
        set
        {
            _font = value;
            _fallbackCache.Clear();
            InvalidateMeasure();
        }
    }

    public ColorPalette? Palette { get; set; }
    public ICursorStyleStrategy CursorStrategy { get; set; } = new BarCursorStrategy();
    public bool CursorBlinkOn { get; set; } = true;
    public bool IsActive { get; set; }
    public double ContentPadding { get; set; } = 8;
    public long ViewTop { get; set; }
    public SelectionSpan? Selection { get; set; }
    public SelectionSpan? Highlight { get; set; }
    public int InitialColumns { get; set; } = 120;
    public int InitialRows { get; set; } = 30;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_font is null) return new Size(0, 0);
        double w = InitialColumns * _font.CellWidth + 2 * ContentPadding;
        double h = InitialRows * _font.CellHeight + 2 * ContentPadding;
        return new Size(
            double.IsInfinity(availableSize.Width) ? w : Math.Min(w, availableSize.Width),
            double.IsInfinity(availableSize.Height) ? h : Math.Min(h, availableSize.Height));
    }

    /// <summary>Клітинка під точкою (стовпець, рядок у видимій області).</summary>
    public (int Column, int Row) HitTestCell(Point p, int columns, int rows)
    {
        if (_font is null) return (0, 0);
        int col = (int)Math.Floor((p.X - ContentPadding) / _font.CellWidth);
        int row = (int)Math.Floor((p.Y - ContentPadding) / _font.CellHeight);
        return (Math.Clamp(col, 0, columns - 1), Math.Clamp(row, 0, rows - 1));
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var emu = Emulator;
        var font = _font;
        var palette = Palette;
        if (emu is null || font is null || palette is null) return;

        int cols, rows, cursorX;
        long top, cursorLine;
        bool cursorVisible, reverse;
        lock (emu.SyncRoot)
        {
            cols = emu.Columns;
            rows = emu.Rows;
            top = Math.Clamp(ViewTop, emu.HistoryStart, emu.ScreenTop);
            EnsureBuffers(rows, cols);
            for (int r = 0; r < rows; r++)
            {
                var dst = _rows[r];
                var line = emu.GetLine(top + r);
                if (line is null)
                {
                    Array.Fill(dst, Cell.Empty);
                    continue;
                }
                int n = Math.Min(cols, line.Length);
                Array.Copy(line.Cells, dst, n);
                if (n < cols) Array.Fill(dst, Cell.Empty, n, cols - n);
            }
            cursorX = Math.Min(emu.CursorX, cols - 1);
            cursorLine = emu.CursorLine;
            cursorVisible = emu.Modes.CursorVisible;
            reverse = emu.Modes.ReverseVideo;
        }

        double pad = ContentPadding, cw = font.CellWidth, ch = font.CellHeight;
        int cursorRow = (int)(cursorLine - top);
        bool cursorInView = cursorVisible && cursorRow >= 0 && cursorRow < rows;
        bool showCursor = cursorInView && (CursorBlinkOn || !IsActive);
        bool invertCursor = showCursor && CursorStrategy.InvertsCell(IsActive);
        uint cursorColor = Pack(palette.Cursor);
        var selectionBrush = GetBrush(Pack(palette.Selection), 0.32);
        var highlightBrush = GetBrush(0xFFFFD500, 0.45);

        for (int r = 0; r < rows; r++)
        {
            var cells = _rows[r];
            double y = pad + r * ch;
            ResolveRow(cells, cols, palette, reverse, invertCursor && r == cursorRow ? cursorX : -1, cursorColor);

            // 1. Фон клітинок (зливаємо сусідні клітинки з однаковим кольором).
            int x = 0;
            while (x < cols)
            {
                if (_bgDefault[x])
                {
                    x++;
                    continue;
                }
                uint color = _bg[x];
                int start = x;
                while (x < cols && !_bgDefault[x] && _bg[x] == color) x++;
                dc.DrawRectangle(GetBrush(color), null, new Rect(pad + start * cw, y, (x - start) * cw, ch));
            }

            // 2. Виділення і підсвітка пошуку.
            DrawSpan(dc, Highlight, top + r, cols, y, cw, ch, pad, highlightBrush);
            DrawSpan(dc, Selection, top + r, cols, y, cw, ch, pad, selectionBrush);

            // 3. Текст.
            DrawText(dc, cells, cols, y, font);

            // 4. Підкреслення, закреслення, надкреслення.
            DrawDecorations(dc, cells, cols, y, font);
        }

        if (showCursor)
        {
            bool wide = (_rows[cursorRow][cursorX].Flags & CellFlags.WideLeading) != 0 && cursorX + 1 < cols;
            var rect = new Rect(pad + cursorX * cw, pad + cursorRow * ch, cw * (wide ? 2 : 1), ch);
            double thickness = Math.Max(1 / font.PixelsPerDip, Math.Round(cw * 0.12 * font.PixelsPerDip) / font.PixelsPerDip);
            CursorStrategy.Draw(dc, rect, GetBrush(cursorColor), thickness, IsActive);
        }
    }

    private void EnsureBuffers(int rows, int cols)
    {
        if (_rows.Length != rows || (rows > 0 && _rows[0].Length != cols))
        {
            _rows = new Cell[rows][];
            for (int i = 0; i < rows; i++) _rows[i] = new Cell[cols];
        }
        if (_fg.Length != cols)
        {
            _fg = new uint[cols];
            _bg = new uint[cols];
            _bgDefault = new bool[cols];
        }
    }

    private void ResolveRow(Cell[] cells, int cols, ColorPalette palette, bool reverse, int invertX, uint cursorColor)
    {
        uint defaultFg = Pack(palette.Foreground);
        uint defaultBg = Pack(palette.Background);
        for (int x = 0; x < cols; x++)
        {
            ref readonly var c = ref cells[x];
            var flags = c.Flags;
            var fgc = c.Foreground;
            if ((flags & CellFlags.Bold) != 0 && fgc.Kind == ColorKind.Indexed && fgc.Index < 8)
                fgc = TermColor.FromIndex(fgc.Index + 8); // «жирний = яскравий», як у класичних терміналах
            uint fg = fgc.IsDefault ? defaultFg : Pack(palette.Resolve(fgc, true));
            uint bg = c.Background.IsDefault ? defaultBg : Pack(palette.Resolve(c.Background, false));
            bool bgDefault = c.Background.IsDefault;
            if (((flags & CellFlags.Inverse) != 0) ^ reverse)
            {
                (fg, bg) = (bg, fg);
                bgDefault = false;
            }
            if ((flags & CellFlags.Dim) != 0) fg = Blend(fg, bg);
            if ((flags & CellFlags.Hidden) != 0) fg = bg;
            _fg[x] = fg;
            _bg[x] = bg;
            _bgDefault[x] = bgDefault;
        }

        if (invertX >= 0 && invertX < cols)
        {
            int w = (cells[invertX].Flags & CellFlags.WideLeading) != 0 && invertX + 1 < cols ? 2 : 1;
            for (int k = 0; k < w; k++)
            {
                _fg[invertX + k] = _bg[invertX + k];
                _bg[invertX + k] = cursorColor;
                _bgDefault[invertX + k] = false;
            }
        }
    }

    private static void DrawSpan(DrawingContext dc, SelectionSpan? span, long line, int cols, double y, double cw, double ch, double pad, Brush brush)
    {
        if (span is not { } s || line < s.Start.Line || line > s.End.Line) return;
        int c0, c1;
        if (s.Block)
        {
            c0 = Math.Min(s.Start.Column, s.End.Column);
            c1 = Math.Max(s.Start.Column, s.End.Column);
        }
        else
        {
            c0 = line == s.Start.Line ? s.Start.Column : 0;
            c1 = line == s.End.Line ? s.End.Column : cols - 1;
        }
        c0 = Math.Clamp(c0, 0, cols - 1);
        c1 = Math.Clamp(c1, 0, cols - 1);
        if (c1 < c0) return;
        dc.DrawRectangle(brush, null, new Rect(pad + c0 * cw, y, (c1 - c0 + 1) * cw, ch));
    }

    private void DrawText(DrawingContext dc, Cell[] cells, int cols, double y, TerminalFont font)
    {
        double pad = ContentPadding, cw = font.CellWidth;
        var glyphs = new List<ushort>(cols);
        var advances = new List<double>(cols);
        int x = 0;
        while (x < cols)
        {
            ref readonly var c = ref cells[x];
            if ((c.Flags & CellFlags.WideTrailing) != 0 || (c.Flags & CellFlags.Hidden) != 0 || c.Rune is ' ' or 0)
            {
                x++;
                continue;
            }
            int width = (c.Flags & CellFlags.WideLeading) != 0 ? 2 : 1;
            int face = FaceIndex(c.Flags);
            var gt = font.Faces[face];
            uint color = _fg[x];
            if (!gt.CharacterToGlyphMap.TryGetValue(c.Rune, out ushort glyph))
            {
                DrawFallback(dc, c.Rune, face, color, pad + x * cw, width * cw, y, font);
                x += width;
                continue;
            }

            glyphs.Clear();
            advances.Clear();
            int start = x;
            glyphs.Add(glyph);
            advances.Add(width * cw);
            x += width;
            while (x < cols)
            {
                ref readonly var n = ref cells[x];
                int rune = n.Rune == 0 ? ' ' : n.Rune;
                if ((n.Flags & CellFlags.WideTrailing) != 0) rune = ' ';
                if (FaceIndex(n.Flags) != face || _fg[x] != color || (n.Flags & CellFlags.Hidden) != 0) break;
                if (!gt.CharacterToGlyphMap.TryGetValue(rune, out ushort g2)) break;
                int w2 = (n.Flags & CellFlags.WideLeading) != 0 && x + 1 < cols ? 2 : 1;
                glyphs.Add(g2);
                advances.Add(w2 * cw);
                x += w2;
            }

            var run = new GlyphRun(gt, 0, false, font.EmSize, (float)font.PixelsPerDip, glyphs.ToArray(),
                new Point(pad + start * cw, y + font.Baseline), advances.ToArray(), null, null, null, null, null, null);
            dc.DrawGlyphRun(GetBrush(color), run);
        }
    }

    private void DrawFallback(DrawingContext dc, int rune, int face, uint color, double cellX, double cellW, double y, TerminalFont font)
    {
        var key = (rune, face, color);
        if (!_fallbackCache.TryGetValue(key, out var ft))
        {
            if (_fallbackCache.Count > 1024) _fallbackCache.Clear();
            var tf = new Typeface(font.FallbackTypefaceFamily,
                (face & 2) != 0 ? FontStyles.Italic : FontStyles.Normal,
                (face & 1) != 0 ? FontWeights.Bold : FontWeights.Normal,
                FontStretches.Normal);
            string text = rune <= 0x10FFFF && (rune < 0xD800 || rune > 0xDFFF) ? char.ConvertFromUtf32(rune) : "�";
            ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, font.EmSize, GetBrush(color), font.PixelsPerDip);
            _fallbackCache[key] = ft;
        }
        double dx = cellX + Math.Max(0, (cellW - ft.WidthIncludingTrailingWhitespace) / 2);
        dc.DrawText(ft, new Point(dx, y + font.Baseline - ft.Baseline));
    }

    private void DrawDecorations(DrawingContext dc, Cell[] cells, int cols, double y, TerminalFont font)
    {
        double pad = ContentPadding, cw = font.CellWidth, t = font.UnderlineThickness;
        int x = 0;
        while (x < cols)
        {
            var flags = cells[x].Flags & DecorationFlags;
            if (flags == 0)
            {
                x++;
                continue;
            }
            uint color = _fg[x];
            int start = x;
            while (x < cols && (cells[x].Flags & DecorationFlags) == flags && _fg[x] == color) x++;
            var brush = GetBrush(color);
            double left = pad + start * cw, width = (x - start) * cw;
            if ((flags & CellFlags.Underline) != 0)
                dc.DrawRectangle(brush, null, new Rect(left, y + font.UnderlineOffset, width, t));
            if ((flags & CellFlags.DoubleUnderline) != 0)
            {
                dc.DrawRectangle(brush, null, new Rect(left, y + font.UnderlineOffset, width, t));
                dc.DrawRectangle(brush, null, new Rect(left, y + font.UnderlineOffset - 2 * t, width, t));
            }
            if ((flags & CellFlags.Strikethrough) != 0)
                dc.DrawRectangle(brush, null, new Rect(left, y + font.StrikeOffset - t / 2, width, t));
            if ((flags & CellFlags.Overline) != 0)
                dc.DrawRectangle(brush, null, new Rect(left, y, width, t));
        }
    }

    private static int FaceIndex(CellFlags flags) =>
        ((flags & CellFlags.Bold) != 0 ? 1 : 0) | ((flags & CellFlags.Italic) != 0 ? 2 : 0);

    private static uint Pack(RgbColor c) => 0xFF000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

    private static uint Blend(uint fg, uint bg)
    {
        uint r = (((fg >> 16) & 0xFF) + ((bg >> 16) & 0xFF)) / 2;
        uint g = (((fg >> 8) & 0xFF) + ((bg >> 8) & 0xFF)) / 2;
        uint b = ((fg & 0xFF) + (bg & 0xFF)) / 2;
        return 0xFF000000u | (r << 16) | (g << 8) | b;
    }

    private SolidColorBrush GetBrush(uint argb, double opacity = 1)
    {
        uint key = opacity >= 1 ? argb : (argb & 0x00FFFFFF) | ((uint)(opacity * 255) << 24);
        if (_brushes.TryGetValue(key, out var brush)) return brush;
        if (_brushes.Count > 512) _brushes.Clear();
        brush = new SolidColorBrush(Color.FromArgb((byte)(key >> 24), (byte)(key >> 16), (byte)(key >> 8), (byte)key));
        brush.Freeze();
        _brushes[key] = brush;
        return brush;
    }
}
