using System.Text;

namespace PsTerminal.Core.Terminal;

/// <summary>Рядок буфера. Wrapped = рядок продовжується в наступному (м'яке перенесення).</summary>
public sealed class TerminalLine
{
    public TerminalLine(int columns)
    {
        Cells = new Cell[columns];
        Array.Fill(Cells, Cell.Empty);
    }

    public Cell[] Cells { get; private set; }
    public bool Wrapped { get; set; }
    public int Length => Cells.Length;

    public void Reset(int columns, Cell blank)
    {
        if (Cells.Length != columns) Cells = new Cell[columns];
        Array.Fill(Cells, blank);
        Wrapped = false;
    }

    public void Resize(int columns, Cell blank)
    {
        if (Cells.Length == columns) return;
        var cells = new Cell[columns];
        int keep = Math.Min(columns, Cells.Length);
        Array.Copy(Cells, cells, keep);
        if (columns > keep) Array.Fill(cells, blank, keep, columns - keep);
        // Не залишаємо «пів широкого символу» на краю.
        if (keep > 0 && (cells[keep - 1].Flags & CellFlags.WideLeading) != 0)
            cells[keep - 1] = blank;
        Cells = cells;
        if (columns < keep) Wrapped = false;
    }

    public bool IsBlank()
    {
        foreach (ref readonly var c in Cells.AsSpan())
            if (!c.IsBlank) return false;
        return true;
    }

    /// <summary>Текст клітинок [start, end) без завершальних пробілів.</summary>
    public string GetText(int start, int end, bool trimEnd = true)
    {
        start = Math.Clamp(start, 0, Cells.Length);
        end = Math.Clamp(end, start, Cells.Length);
        var sb = new StringBuilder(end - start);
        for (int i = start; i < end; i++)
        {
            ref readonly var c = ref Cells[i];
            if ((c.Flags & CellFlags.WideTrailing) != 0) continue;
            AppendRune(sb, c.Rune == 0 ? ' ' : c.Rune);
        }
        if (trimEnd)
        {
            int len = sb.Length;
            while (len > 0 && sb[len - 1] == ' ') len--;
            sb.Length = len;
        }
        return sb.ToString();
    }

    /// <summary>Текст рядка і відповідність «індекс символу → стовпець» (для пошуку).</summary>
    public string GetTextWithMap(out int[] columnOfChar)
    {
        var sb = new StringBuilder(Cells.Length);
        var map = new List<int>(Cells.Length);
        for (int i = 0; i < Cells.Length; i++)
        {
            ref readonly var c = ref Cells[i];
            if ((c.Flags & CellFlags.WideTrailing) != 0) continue;
            int before = sb.Length;
            AppendRune(sb, c.Rune == 0 ? ' ' : c.Rune);
            for (int k = before; k < sb.Length; k++) map.Add(i);
        }
        columnOfChar = map.ToArray();
        return sb.ToString();
    }

    internal static void AppendRune(StringBuilder sb, int rune)
    {
        if (rune < 0x10000) sb.Append((char)rune);
        else if (rune <= 0x10FFFF) sb.Append(char.ConvertFromUtf32(rune));
        else sb.Append('�');
    }
}
