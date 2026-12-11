namespace PsTerminal.Core.Terminal;

/// <summary>Збережений стан курсора (DECSC/DECRC).</summary>
public sealed record SavedCursor(int X, int Y, TextStyle Style, bool OriginMode, bool PendingWrap, bool G0LineDrawing, bool G1LineDrawing, bool ShiftOut);

/// <summary>
/// Буфер екрана: видимі рядки + (для основного буфера) історія прокрутки, курсор і поля прокрутки.
/// Термінал має два буфери — основний і альтернативний (для повноекранних програм).
/// </summary>
public sealed class ScreenBuffer
{
    public ScreenBuffer(int columns, int rows, int scrollbackCapacity, bool hasHistory)
    {
        Columns = columns;
        Rows = rows;
        Lines = new TerminalLine[rows];
        for (int i = 0; i < rows; i++) Lines[i] = new TerminalLine(columns);
        History = hasHistory ? new Scrollback(scrollbackCapacity) : null;
        ScrollTop = 0;
        ScrollBottom = rows - 1;
    }

    public int Columns { get; private set; }
    public int Rows { get; private set; }
    public TerminalLine[] Lines { get; private set; }
    public Scrollback? History { get; }

    public int CursorX { get; set; }
    public int CursorY { get; set; }
    public bool PendingWrap { get; set; }
    public int ScrollTop { get; set; }
    public int ScrollBottom { get; set; }
    public SavedCursor? Saved { get; set; }

    public long HistoryStart => History?.Dropped ?? 0;
    public int HistoryCount => History?.Count ?? 0;
    /// <summary>Абсолютний номер першого рядка екрана.</summary>
    public long ScreenTop => HistoryStart + HistoryCount;

    public TerminalLine? GetLine(long absolute)
    {
        long rel = absolute - HistoryStart;
        if (rel < 0) return null;
        if (rel < HistoryCount) return History![(int)rel];
        rel -= HistoryCount;
        return rel < Rows ? Lines[rel] : null;
    }

    /// <summary>Прокрутити область [top, bottom] вгору на n рядків. Рядки з верху екрана можуть іти в історію.</summary>
    public void ScrollUp(int top, int bottom, int n, Cell blank, bool toHistory)
    {
        n = Math.Min(n, bottom - top + 1);
        for (int i = 0; i < n; i++)
        {
            var gone = Lines[top];
            Array.Copy(Lines, top + 1, Lines, top, bottom - top);
            TerminalLine fresh;
            if (toHistory && History != null && top == 0)
            {
                var recycled = History.Push(gone);
                fresh = recycled ?? new TerminalLine(Columns);
            }
            else
            {
                fresh = gone;
            }
            fresh.Reset(Columns, blank);
            Lines[bottom] = fresh;
        }
    }

    /// <summary>Прокрутити область [top, bottom] вниз на n рядків (нові порожні рядки зверху).</summary>
    public void ScrollDown(int top, int bottom, int n, Cell blank)
    {
        n = Math.Min(n, bottom - top + 1);
        for (int i = 0; i < n; i++)
        {
            var reused = Lines[bottom];
            Array.Copy(Lines, top, Lines, top + 1, bottom - top);
            reused.Reset(Columns, blank);
            Lines[top] = reused;
        }
    }

    public void Clear(Cell blank)
    {
        foreach (var line in Lines) line.Reset(Columns, blank);
    }

    public void Resize(int columns, int rows)
    {
        var blank = Cell.Empty;
        if (columns != Columns)
        {
            foreach (var line in Lines) line.Resize(columns, blank);
            Columns = columns;
        }

        if (rows < Rows)
        {
            int excess = Rows - rows;
            // Спершу прибираємо порожні рядки під курсором, потім — верхні рядки (вони йдуть в історію).
            int fromBottom = 0;
            for (int r = Rows - 1; r > CursorY && fromBottom < excess; r--)
            {
                if (Lines[r].IsBlank()) fromBottom++;
                else break;
            }
            int fromTop = excess - fromBottom;
            for (int i = 0; i < fromTop; i++)
                History?.Push(Lines[i]);
            var lines = new TerminalLine[rows];
            Array.Copy(Lines, fromTop, lines, 0, rows);
            Lines = lines;
            CursorY -= fromTop;
            if (Saved is { } s) Saved = s with { Y = Math.Clamp(s.Y - fromTop, 0, rows - 1) };
        }
        else if (rows > Rows)
        {
            var lines = new TerminalLine[rows];
            Array.Copy(Lines, lines, Rows);
            for (int i = Rows; i < rows; i++) lines[i] = new TerminalLine(columns);
            Lines = lines;
        }

        Rows = rows;
        ScrollTop = 0;
        ScrollBottom = rows - 1;
        CursorX = Math.Clamp(CursorX, 0, columns - 1);
        CursorY = Math.Clamp(CursorY, 0, rows - 1);
        PendingWrap = false;
    }
}
