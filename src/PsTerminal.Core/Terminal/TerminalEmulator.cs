using System.Text;
using PsTerminal.Core.Interpreter;

namespace PsTerminal.Core.Terminal;

/// <summary>Точка в буфері: абсолютний номер рядка і стовпець.</summary>
public readonly record struct BufferPoint(long Line, int Column) : IComparable<BufferPoint>
{
    public int CompareTo(BufferPoint other) => Line != other.Line ? Line.CompareTo(other.Line) : Column.CompareTo(other.Column);
    public static bool operator <(BufferPoint a, BufferPoint b) => a.CompareTo(b) < 0;
    public static bool operator >(BufferPoint a, BufferPoint b) => a.CompareTo(b) > 0;
    public static bool operator <=(BufferPoint a, BufferPoint b) => a.CompareTo(b) <= 0;
    public static bool operator >=(BufferPoint a, BufferPoint b) => a.CompareTo(b) >= 0;
}

/// <summary>
/// ПАТЕРН INTERPRETER — «контекст». Емулятор терміналу: тримає стан екрана (буфери, курсор, стиль, режими)
/// і надає операції, які викликають вирази під час інтерпретації.
/// Потокобезпечність: усі зміни і читання — під <see cref="SyncRoot"/>.
/// </summary>
public sealed class TerminalEmulator
{
    private static readonly int[] DecSpecialGraphics =
    [
        // 0x5F..0x7E
        0x00A0, 0x25C6, 0x2592, 0x2409, 0x240C, 0x240D, 0x240A, 0x00B0, 0x00B1, 0x2424, 0x240B, 0x2518,
        0x2510, 0x250C, 0x2514, 0x253C, 0x23BA, 0x23BB, 0x2500, 0x23BC, 0x23BD, 0x251C, 0x2524, 0x2534,
        0x252C, 0x2502, 0x2264, 0x2265, 0x03C0, 0x2260, 0x00A3, 0x00B7,
    ];

    private readonly VtParser _parser;
    private readonly Decoder _decoder = new UTF8Encoding(false).GetDecoder();
    private char[] _chars = new char[8192];
    private readonly ScreenBuffer _main;
    private readonly ScreenBuffer _alt;
    private ScreenBuffer _active;
    private TextStyle _style;
    private bool[] _tabStops;
    private int _lastRune = ' ';
    private bool _g0LineDrawing;
    private bool _g1LineDrawing;
    private bool _shiftOut;

    public TerminalEmulator(int columns = 120, int rows = 30, int scrollback = 9000)
    {
        columns = Math.Max(columns, 2);
        rows = Math.Max(rows, 1);
        _main = new ScreenBuffer(columns, rows, scrollback, hasHistory: true);
        _alt = new ScreenBuffer(columns, rows, 0, hasHistory: false);
        _active = _main;
        _tabStops = CreateTabStops(columns);
        _parser = new VtParser(expr => expr.Interpret(this));
    }

    public object SyncRoot { get; } = new();
    public TerminalModes Modes { get; } = new();
    public string Title { get; private set; } = "";
    public string? WorkingDirectory { get; private set; }
    /// <summary>Форма курсора, яку запросила програма (DECSCUSR); 0 — за налаштуваннями.</summary>
    public int RequestedCursorShape { get; private set; }

    /// <summary>Лічильник змін — для оптимізації перемальовування.</summary>
    public long Revision { get; private set; }

    public event Action<string>? TitleChanged;
    public event Action<string>? WorkingDirectoryChanged;
    /// <summary>Відповідь терміналу програмі (DSR, DA …) — треба відправити як введення.</summary>
    public event Action<string>? ResponseRequested;
    public event Action? BellRang;
    public event Action? BufferSwitched;
    public event Action<int>? CursorShapeChanged;

    // ───────────── Вхідні дані ─────────────

    public void Feed(ReadOnlySpan<byte> data)
    {
        lock (SyncRoot)
        {
            int max = _decoder.GetCharCount(data, flush: false);
            if (_chars.Length < max) _chars = new char[Math.Max(max, _chars.Length * 2)];
            int n = _decoder.GetChars(data, _chars, flush: false);
            _parser.Parse(_chars.AsSpan(0, n));
            Revision++;
        }
    }

    public void FeedText(string text)
    {
        lock (SyncRoot)
        {
            _parser.Parse(text);
            Revision++;
        }
    }

    // ───────────── Стан для відображення ─────────────

    public int Columns => _active.Columns;
    public int Rows => _active.Rows;
    public bool IsAlternateScreen => _active == _alt;
    public long HistoryStart => _active.HistoryStart;
    public int HistoryCount => _active.HistoryCount;
    public long ScreenTop => _active.ScreenTop;
    public int CursorX => _active.CursorX;
    public int CursorY => _active.CursorY;
    public long CursorLine => _active.ScreenTop + _active.CursorY;
    public int ScrollbackCapacity => _main.History?.Capacity ?? 0;

    public TerminalLine? GetLine(long absolute) => _active.GetLine(absolute);

    public void Resize(int columns, int rows)
    {
        columns = Math.Max(columns, 2);
        rows = Math.Max(rows, 1);
        lock (SyncRoot)
        {
            if (columns == _main.Columns && rows == _main.Rows) return;
            _main.Resize(columns, rows);
            _alt.Resize(columns, rows);
            var stops = CreateTabStops(columns);
            Array.Copy(_tabStops, stops, Math.Min(_tabStops.Length, stops.Length));
            _tabStops = stops;
            Revision++;
        }
    }

    public void SetScrollbackCapacity(int lines)
    {
        lock (SyncRoot)
        {
            _main.History?.SetCapacity(lines);
            Revision++;
        }
    }

    public void ClearScrollback()
    {
        lock (SyncRoot)
        {
            _main.History?.Clear();
            Revision++;
        }
    }

    /// <summary>Текст між двома точками (включно з кінцевою клітинкою).</summary>
    public string GetText(BufferPoint start, BufferPoint end, bool rectangular = false)
    {
        if (end < start) (start, end) = (end, start);
        var sb = new StringBuilder();
        lock (SyncRoot)
        {
            for (long line = start.Line; line <= end.Line; line++)
            {
                var l = _active.GetLine(line);
                if (l is null) continue;
                int from = rectangular || line == start.Line ? start.Column : 0;
                int to = rectangular || line == end.Line ? end.Column + 1 : l.Length;
                if (rectangular && from > to - 1) (from, to) = (end.Column, start.Column + 1);
                sb.Append(l.GetText(from, to));
                bool last = line == end.Line;
                if (!last && (rectangular || !l.Wrapped || to < l.Length)) sb.Append("\r\n");
            }
        }
        return sb.ToString();
    }

    /// <summary>Пошук тексту в буфері (без урахування регістру). Повертає початок і кінець збігу.</summary>
    public (BufferPoint Start, BufferPoint End)? Find(string query, BufferPoint from, bool backwards)
    {
        if (string.IsNullOrEmpty(query)) return null;
        lock (SyncRoot)
        {
            long first = _active.HistoryStart;
            long last = _active.ScreenTop + _active.Rows - 1;
            long total = last - first + 1;
            long line = Math.Clamp(from.Line, first, last);
            for (long step = 0; step <= total; step++)
            {
                var l = _active.GetLine(line);
                if (l != null)
                {
                    var text = l.GetTextWithMap(out var map);
                    int idx;
                    if (backwards)
                    {
                        int startAt = step == 0 ? CharIndexBefore(map, from.Column) : text.Length - 1;
                        idx = startAt < 0 ? -1 : text.LastIndexOf(query, Math.Min(startAt, text.Length - 1), StringComparison.CurrentCultureIgnoreCase);
                    }
                    else
                    {
                        int startAt = step == 0 ? CharIndexAfter(map, from.Column) : 0;
                        idx = startAt >= text.Length ? -1 : text.IndexOf(query, startAt, StringComparison.CurrentCultureIgnoreCase);
                    }
                    if (idx >= 0)
                    {
                        int startCol = map[idx];
                        int endCol = map[Math.Min(idx + query.Length - 1, map.Length - 1)];
                        return (new BufferPoint(line, startCol), new BufferPoint(line, endCol));
                    }
                }
                line = backwards ? (line == first ? last : line - 1) : (line == last ? first : line + 1);
            }
        }
        return null;
    }

    private static int CharIndexBefore(int[] map, int column)
    {
        for (int i = map.Length - 1; i >= 0; i--)
            if (map[i] < column) return i;
        return -1;
    }

    private static int CharIndexAfter(int[] map, int column)
    {
        for (int i = 0; i < map.Length; i++)
            if (map[i] > column) return i;
        return map.Length;
    }

    // ───────────── Операції інтерпретатора ─────────────

    internal ref TextStyle CurrentStyle => ref _style;

    private Cell BlankCell => Cell.Blank(_style.Background);

    internal void Print(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            int rune = text[i];
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                rune = char.ConvertToUtf32(text[i], text[i + 1]);
                i++;
            }
            else if (char.IsSurrogate(text[i]))
            {
                rune = 0xFFFD;
            }

            bool lineDrawing = _shiftOut ? _g1LineDrawing : _g0LineDrawing;
            if (lineDrawing && rune >= 0x5F && rune <= 0x7E) rune = DecSpecialGraphics[rune - 0x5F];
            PrintRune(rune);
        }
    }

    private void PrintRune(int rune)
    {
        int width = CharWidth.Of(rune);
        if (width == 0) return; // комбіновані символи не займають клітинку
        var buf = _active;
        int cols = buf.Columns;

        if (buf.PendingWrap)
        {
            if (Modes.AutoWrap)
            {
                buf.Lines[buf.CursorY].Wrapped = true;
                buf.CursorX = 0;
                Index();
            }
            buf.PendingWrap = false;
        }

        if (width == 2 && buf.CursorX >= cols - 1)
        {
            if (Modes.AutoWrap && cols > 1)
            {
                var l = buf.Lines[buf.CursorY];
                l.Cells[buf.CursorX] = BlankCell;
                l.Wrapped = true;
                buf.CursorX = 0;
                Index();
            }
            else
            {
                width = 1;
            }
        }

        if (Modes.InsertMode) InsertCharacters(width);

        var line = buf.Lines[buf.CursorY];
        int x = buf.CursorX;
        ClearWideRemnants(line, x, width);
        var flags = _style.Flags & CellFlags.StyleMask;
        line.Cells[x] = new Cell
        {
            Rune = rune,
            Foreground = _style.Foreground,
            Background = _style.Background,
            Flags = width == 2 ? flags | CellFlags.WideLeading : flags,
        };
        if (width == 2)
        {
            line.Cells[x + 1] = new Cell
            {
                Rune = 0,
                Foreground = _style.Foreground,
                Background = _style.Background,
                Flags = flags | CellFlags.WideTrailing,
            };
        }
        _lastRune = rune;

        int next = x + width;
        if (next >= cols)
        {
            buf.CursorX = cols - 1;
            buf.PendingWrap = Modes.AutoWrap;
        }
        else
        {
            buf.CursorX = next;
        }
    }

    private void ClearWideRemnants(TerminalLine line, int x, int width)
    {
        var cells = line.Cells;
        if ((cells[x].Flags & CellFlags.WideTrailing) != 0 && x > 0)
            cells[x - 1] = Cell.Blank(cells[x - 1].Background);
        int end = x + width - 1;
        if (end < cells.Length && (cells[end].Flags & CellFlags.WideLeading) != 0 && end + 1 < cells.Length)
            cells[end + 1] = Cell.Blank(cells[end + 1].Background);
    }

    internal void Bell() => BellRang?.Invoke();

    internal void Backspace()
    {
        var b = _active;
        b.PendingWrap = false;
        if (b.CursorX > 0) b.CursorX--;
    }

    internal void Tab()
    {
        var b = _active;
        int x = b.CursorX + 1;
        while (x < b.Columns - 1 && !_tabStops[x]) x++;
        b.CursorX = Math.Min(x, b.Columns - 1);
        b.PendingWrap = false;
    }

    internal void BackTab(int n)
    {
        var b = _active;
        for (int i = 0; i < n && b.CursorX > 0; i++)
        {
            int x = b.CursorX - 1;
            while (x > 0 && !_tabStops[x]) x--;
            b.CursorX = x;
        }
        b.PendingWrap = false;
    }

    internal void SetTabStop()
    {
        if (_active.CursorX < _tabStops.Length) _tabStops[_active.CursorX] = true;
    }

    internal void ClearTabStop(int mode)
    {
        if (mode == 0 && _active.CursorX < _tabStops.Length) _tabStops[_active.CursorX] = false;
        else if (mode == 3) Array.Clear(_tabStops);
    }

    internal void LineFeed()
    {
        Index();
        if (Modes.LineFeedNewLine) _active.CursorX = 0;
    }

    internal void CarriageReturn()
    {
        _active.CursorX = 0;
        _active.PendingWrap = false;
    }

    internal void ShiftOut() => _shiftOut = true;
    internal void ShiftIn() => _shiftOut = false;

    internal void Index()
    {
        var b = _active;
        b.PendingWrap = false;
        if (b.CursorY == b.ScrollBottom)
        {
            bool fullScreen = b.ScrollTop == 0 && b.ScrollBottom == b.Rows - 1;
            b.ScrollUp(b.ScrollTop, b.ScrollBottom, 1, BlankCell, toHistory: fullScreen);
        }
        else if (b.CursorY < b.Rows - 1)
        {
            b.CursorY++;
        }
    }

    internal void ReverseIndex()
    {
        var b = _active;
        b.PendingWrap = false;
        if (b.CursorY == b.ScrollTop) b.ScrollDown(b.ScrollTop, b.ScrollBottom, 1, BlankCell);
        else if (b.CursorY > 0) b.CursorY--;
    }

    internal void NextLine()
    {
        Index();
        _active.CursorX = 0;
    }

    internal void SaveCursor()
    {
        var b = _active;
        b.Saved = new SavedCursor(b.CursorX, b.CursorY, _style, Modes.OriginMode, b.PendingWrap, _g0LineDrawing, _g1LineDrawing, _shiftOut);
    }

    internal void RestoreCursor()
    {
        var b = _active;
        if (b.Saved is { } s)
        {
            b.CursorX = Math.Clamp(s.X, 0, b.Columns - 1);
            b.CursorY = Math.Clamp(s.Y, 0, b.Rows - 1);
            _style = s.Style;
            Modes.OriginMode = s.OriginMode;
            b.PendingWrap = s.PendingWrap && b.CursorX == b.Columns - 1;
            _g0LineDrawing = s.G0LineDrawing;
            _g1LineDrawing = s.G1LineDrawing;
            _shiftOut = s.ShiftOut;
        }
        else
        {
            b.CursorX = 0;
            b.CursorY = 0;
            b.PendingWrap = false;
        }
    }

    internal void DesignateCharset(int slot, char charset)
    {
        bool lineDrawing = charset == '0';
        if (slot == 0) _g0LineDrawing = lineDrawing;
        else _g1LineDrawing = lineDrawing;
    }

    internal void ScreenAlignmentTest()
    {
        var b = _active;
        foreach (var line in b.Lines)
            line.Reset(b.Columns, new Cell { Rune = 'E' });
        b.CursorX = 0;
        b.CursorY = 0;
    }

    internal void FullReset()
    {
        if (_active == _alt) SwitchBuffer(toAlternate: false, clear: false);
        Modes.Reset();
        _style = TextStyle.Default;
        _g0LineDrawing = _g1LineDrawing = _shiftOut = false;
        _main.Clear(Cell.Empty);
        _main.History?.Clear();
        _main.ScrollTop = 0;
        _main.ScrollBottom = _main.Rows - 1;
        _main.CursorX = _main.CursorY = 0;
        _main.PendingWrap = false;
        _main.Saved = null;
        _tabStops = CreateTabStops(_main.Columns);
        SetCursorShape(0);
    }

    internal void SoftReset()
    {
        Modes.InsertMode = false;
        Modes.OriginMode = false;
        Modes.AutoWrap = true;
        Modes.CursorVisible = true;
        Modes.ApplicationCursorKeys = false;
        Modes.ApplicationKeypad = false;
        _style = TextStyle.Default;
        _active.ScrollTop = 0;
        _active.ScrollBottom = _active.Rows - 1;
        _active.Saved = null;
        _g0LineDrawing = _g1LineDrawing = _shiftOut = false;
    }

    // ── Курсор ──

    internal void CursorUp(int n)
    {
        var b = _active;
        int top = b.CursorY >= b.ScrollTop ? b.ScrollTop : 0;
        b.CursorY = Math.Max(b.CursorY - n, top);
        b.PendingWrap = false;
    }

    internal void CursorDown(int n)
    {
        var b = _active;
        int bottom = b.CursorY <= b.ScrollBottom ? b.ScrollBottom : b.Rows - 1;
        b.CursorY = Math.Min(b.CursorY + n, bottom);
        b.PendingWrap = false;
    }

    internal void CursorForward(int n)
    {
        var b = _active;
        b.CursorX = Math.Min(b.CursorX + n, b.Columns - 1);
        b.PendingWrap = false;
    }

    internal void CursorBackward(int n)
    {
        var b = _active;
        b.CursorX = Math.Max(b.CursorX - n, 0);
        b.PendingWrap = false;
    }

    internal void CursorToColumn(int column1)
    {
        var b = _active;
        b.CursorX = Math.Clamp(column1 - 1, 0, b.Columns - 1);
        b.PendingWrap = false;
    }

    internal void CursorToRow(int row1)
    {
        var b = _active;
        int offset = Modes.OriginMode ? b.ScrollTop : 0;
        int max = Modes.OriginMode ? b.ScrollBottom : b.Rows - 1;
        b.CursorY = Math.Clamp(row1 - 1 + offset, offset, max);
        b.PendingWrap = false;
    }

    internal void CursorPosition(int row1, int column1)
    {
        CursorToRow(row1);
        CursorToColumn(column1);
    }

    // ── Стирання і редагування ──

    internal void EraseInDisplay(int mode)
    {
        var b = _active;
        var blank = BlankCell;
        switch (mode)
        {
            case 0:
                EraseInLine(0);
                for (int y = b.CursorY + 1; y < b.Rows; y++) b.Lines[y].Reset(b.Columns, blank);
                break;
            case 1:
                EraseInLine(1);
                for (int y = 0; y < b.CursorY; y++) b.Lines[y].Reset(b.Columns, blank);
                break;
            case 2:
                b.Clear(blank);
                break;
            case 3:
                b.History?.Clear();
                break;
        }
        b.PendingWrap = false;
    }

    internal void EraseInLine(int mode)
    {
        var b = _active;
        var line = b.Lines[b.CursorY];
        var blank = BlankCell;
        switch (mode)
        {
            case 0:
                Array.Fill(line.Cells, blank, b.CursorX, b.Columns - b.CursorX);
                line.Wrapped = false;
                break;
            case 1:
                Array.Fill(line.Cells, blank, 0, b.CursorX + 1);
                break;
            case 2:
                line.Reset(b.Columns, blank);
                break;
        }
        FixWideAt(line, b.CursorX);
        b.PendingWrap = false;
    }

    internal void EraseCharacters(int n)
    {
        var b = _active;
        var line = b.Lines[b.CursorY];
        n = Math.Min(n, b.Columns - b.CursorX);
        Array.Fill(line.Cells, BlankCell, b.CursorX, n);
        FixWideAt(line, b.CursorX);
        FixWideAt(line, b.CursorX + n);
        b.PendingWrap = false;
    }

    internal void InsertCharacters(int n)
    {
        var b = _active;
        var cells = b.Lines[b.CursorY].Cells;
        int x = b.CursorX;
        n = Math.Min(n, b.Columns - x);
        Array.Copy(cells, x, cells, x + n, b.Columns - x - n);
        Array.Fill(cells, BlankCell, x, n);
        b.PendingWrap = false;
    }

    internal void DeleteCharacters(int n)
    {
        var b = _active;
        var cells = b.Lines[b.CursorY].Cells;
        int x = b.CursorX;
        n = Math.Min(n, b.Columns - x);
        Array.Copy(cells, x + n, cells, x, b.Columns - x - n);
        Array.Fill(cells, BlankCell, b.Columns - n, n);
        FixWideAt(b.Lines[b.CursorY], x);
        b.PendingWrap = false;
    }

    internal void InsertLines(int n)
    {
        var b = _active;
        if (b.CursorY < b.ScrollTop || b.CursorY > b.ScrollBottom) return;
        b.ScrollDown(b.CursorY, b.ScrollBottom, n, BlankCell);
        b.CursorX = 0;
        b.PendingWrap = false;
    }

    internal void DeleteLines(int n)
    {
        var b = _active;
        if (b.CursorY < b.ScrollTop || b.CursorY > b.ScrollBottom) return;
        b.ScrollUp(b.CursorY, b.ScrollBottom, n, BlankCell, toHistory: false);
        b.CursorX = 0;
        b.PendingWrap = false;
    }

    internal void ScrollUp(int n) => _active.ScrollUp(_active.ScrollTop, _active.ScrollBottom, n, BlankCell, toHistory: false);

    internal void ScrollDown(int n) => _active.ScrollDown(_active.ScrollTop, _active.ScrollBottom, n, BlankCell);

    internal void RepeatLastCharacter(int n)
    {
        n = Math.Min(n, 65535);
        for (int i = 0; i < n; i++) PrintRune(_lastRune);
    }

    internal void SetScrollRegion(int top1, int bottom1)
    {
        var b = _active;
        int top = top1 <= 0 ? 0 : top1 - 1;
        int bottom = bottom1 <= 0 ? b.Rows - 1 : Math.Min(bottom1 - 1, b.Rows - 1);
        if (top >= bottom) return;
        b.ScrollTop = top;
        b.ScrollBottom = bottom;
        b.CursorX = 0;
        b.CursorY = Modes.OriginMode ? top : 0;
        b.PendingWrap = false;
    }

    private static void FixWideAt(TerminalLine line, int x)
    {
        var cells = line.Cells;
        if (x < 0 || x >= cells.Length) return;
        if ((cells[x].Flags & CellFlags.WideTrailing) != 0 && (x == 0 || (cells[x - 1].Flags & CellFlags.WideLeading) == 0))
            cells[x] = Cell.Blank(cells[x].Background);
        if ((cells[x].Flags & CellFlags.WideLeading) != 0 && (x + 1 >= cells.Length || (cells[x + 1].Flags & CellFlags.WideTrailing) == 0))
            cells[x] = Cell.Blank(cells[x].Background);
        if (x > 0 && (cells[x - 1].Flags & CellFlags.WideLeading) != 0 && (cells[x].Flags & CellFlags.WideTrailing) == 0)
            cells[x - 1] = Cell.Blank(cells[x - 1].Background);
    }

    // ── Режими ──

    internal void SetMode(int mode, bool dec, bool enable)
    {
        if (!dec)
        {
            switch (mode)
            {
                case 4: Modes.InsertMode = enable; break;
                case 20: Modes.LineFeedNewLine = enable; break;
            }
            return;
        }

        switch (mode)
        {
            case 1: Modes.ApplicationCursorKeys = enable; break;
            case 5: Modes.ReverseVideo = enable; break;
            case 6:
                Modes.OriginMode = enable;
                CursorPosition(1, 1);
                break;
            case 7: Modes.AutoWrap = enable; break;
            case 12: Modes.CursorBlink = enable; break;
            case 25: Modes.CursorVisible = enable; break;
            case 9:
            case 1000:
            case 1002:
            case 1003:
                if (enable) Modes.MouseTracking = (MouseTrackingMode)mode;
                else if (Modes.MouseTracking == (MouseTrackingMode)mode) Modes.MouseTracking = MouseTrackingMode.None;
                break;
            case 1004: Modes.FocusEvents = enable; break;
            case 1006: Modes.SgrMouse = enable; break;
            case 2004: Modes.BracketedPaste = enable; break;
            case 47:
            case 1047:
                SwitchBuffer(enable, clear: enable && mode == 1047);
                break;
            case 1048:
                if (enable) SaveCursor();
                else RestoreCursor();
                break;
            case 1049:
                if (enable)
                {
                    SaveCursor();
                    SwitchBuffer(true, clear: true);
                }
                else
                {
                    SwitchBuffer(false, clear: false);
                    RestoreCursor();
                }
                break;
        }
    }

    private void SwitchBuffer(bool toAlternate, bool clear)
    {
        var target = toAlternate ? _alt : _main;
        if (_active == target)
        {
            if (clear) target.Clear(Cell.Empty);
            return;
        }
        target.CursorX = Math.Clamp(_active.CursorX, 0, target.Columns - 1);
        target.CursorY = Math.Clamp(_active.CursorY, 0, target.Rows - 1);
        target.PendingWrap = false;
        if (clear) target.Clear(Cell.Empty);
        if (toAlternate)
        {
            target.ScrollTop = 0;
            target.ScrollBottom = target.Rows - 1;
        }
        _active = target;
        BufferSwitched?.Invoke();
    }

    // ── Звіти, заголовок, курсор ──

    internal void Respond(string response) => ResponseRequested?.Invoke(response);

    internal void ReportStatus(int code, bool dec)
    {
        var b = _active;
        if (code == 5) Respond("\x1b[0n");
        else if (code == 6)
        {
            int row = b.CursorY + 1 - (Modes.OriginMode ? b.ScrollTop : 0);
            Respond(dec ? $"\x1b[?{row};{b.CursorX + 1}R" : $"\x1b[{row};{b.CursorX + 1}R");
        }
    }

    internal void ReportMode(int mode, bool dec)
    {
        int state;
        if (dec)
        {
            bool? value = mode switch
            {
                1 => Modes.ApplicationCursorKeys,
                5 => Modes.ReverseVideo,
                6 => Modes.OriginMode,
                7 => Modes.AutoWrap,
                12 => Modes.CursorBlink,
                25 => Modes.CursorVisible,
                1000 or 1002 or 1003 or 9 => Modes.MouseTracking == (MouseTrackingMode)mode,
                1004 => Modes.FocusEvents,
                1006 => Modes.SgrMouse,
                1049 or 1047 or 47 => IsAlternateScreen,
                2004 => Modes.BracketedPaste,
                _ => null,
            };
            state = value is null ? 0 : value.Value ? 1 : 2;
            Respond($"\x1b[?{mode};{state}$y");
        }
        else
        {
            bool? value = mode switch
            {
                4 => Modes.InsertMode,
                20 => Modes.LineFeedNewLine,
                _ => null,
            };
            state = value is null ? 0 : value.Value ? 1 : 2;
            Respond($"\x1b[{mode};{state}$y");
        }
    }

    internal void SetTitle(string title)
    {
        if (title == Title) return;
        Title = title;
        TitleChanged?.Invoke(title);
    }

    internal void SetWorkingDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path == WorkingDirectory) return;
        WorkingDirectory = path;
        WorkingDirectoryChanged?.Invoke(path);
    }

    internal void SetCursorShape(int shape)
    {
        RequestedCursorShape = Math.Clamp(shape, 0, 6);
        if (shape is 1 or 3 or 5) Modes.CursorBlink = true;
        else if (shape is 2 or 4 or 6) Modes.CursorBlink = false;
        CursorShapeChanged?.Invoke(RequestedCursorShape);
    }

    private static bool[] CreateTabStops(int columns)
    {
        var stops = new bool[columns];
        for (int i = 8; i < columns; i += 8) stops[i] = true;
        return stops;
    }
}
