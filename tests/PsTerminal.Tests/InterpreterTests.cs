using PsTerminal.Core.Interpreter;
using PsTerminal.Core.Terminal;

namespace PsTerminal.Tests;

public class InterpreterTests
{
    private static string Row(TerminalEmulator t, int row) => t.GetLine(t.ScreenTop + row)!.GetText(0, t.Columns);

    [Fact]
    public void Parser_Produces_Expressions_For_Mixed_Input()
    {
        var list = new List<IVtExpression>();
        var parser = new VtParser(list.Add);
        parser.Parse("ab\x1b[1;31mc\r\n\x1b]0;T\x07");
        Assert.Collection(list,
            e => Assert.Equal("ab", Assert.IsType<PrintExpression>(e).Text),
            e => Assert.IsType<SgrExpression>(e),
            e => Assert.Equal("c", Assert.IsType<PrintExpression>(e).Text),
            e => Assert.Equal('\r', Assert.IsType<ControlExpression>(e).Code),
            e => Assert.Equal('\n', Assert.IsType<ControlExpression>(e).Code),
            e => Assert.Equal("0;T", Assert.IsType<OscExpression>(e).Data));
    }

    [Fact]
    public void Sequence_Split_Across_Chunks_Is_Parsed()
    {
        var t = new TerminalEmulator(20, 5);
        t.FeedText("\x1b[");
        t.FeedText("3");
        t.FeedText("2mX");
        var cell = t.GetLine(t.ScreenTop)!.Cells[0];
        Assert.Equal('X', cell.Rune);
        Assert.Equal(TermColor.FromIndex(2), cell.Foreground);
    }

    [Fact]
    public void Sgr_TrueColor_Semicolon_And_Colon_Forms()
    {
        var t = new TerminalEmulator(20, 5);
        t.FeedText("\x1b[38;2;10;20;30mA\x1b[48:2::1:2:3mB\x1b[38;5;196mC\x1b[0mD");
        var cells = t.GetLine(t.ScreenTop)!.Cells;
        Assert.Equal(TermColor.FromRgb(10, 20, 30), cells[0].Foreground);
        Assert.Equal(TermColor.FromRgb(1, 2, 3), cells[1].Background);
        Assert.Equal(TermColor.FromIndex(196), cells[2].Foreground);
        Assert.True(cells[3].Foreground.IsDefault && cells[3].Background.IsDefault);
    }

    [Fact]
    public void Cursor_Position_And_Erase()
    {
        var t = new TerminalEmulator(10, 3);
        t.FeedText("aaaaaaaaaa\r\nbbbbbbbbbb\r\ncccccccccc");
        t.FeedText("\x1b[2;3H\x1b[K");
        Assert.Equal("bb", Row(t, 1));
        t.FeedText("\x1b[1;5H\x1b[1K");
        Assert.Equal("     aaaaa", Row(t, 0));
        t.FeedText("\x1b[2J");
        Assert.Equal("", Row(t, 2));
    }

    [Fact]
    public void Autowrap_Marks_Line_Wrapped_And_Copy_Joins()
    {
        var t = new TerminalEmulator(5, 3);
        t.FeedText("12345678");
        Assert.Equal("12345", Row(t, 0));
        Assert.Equal("678", Row(t, 1));
        Assert.True(t.GetLine(t.ScreenTop)!.Wrapped);
        var text = t.GetText(new BufferPoint(t.ScreenTop, 0), new BufferPoint(t.ScreenTop + 1, 4));
        Assert.Equal("12345678", text);
    }

    [Fact]
    public void Lines_Scroll_Into_History()
    {
        var t = new TerminalEmulator(10, 3, scrollback: 100);
        for (int i = 0; i < 10; i++) t.FeedText($"line{i}\r\n");
        Assert.Equal(8, t.HistoryCount);
        Assert.Equal("line0", t.GetLine(t.HistoryStart)!.GetText(0, 10));
        Assert.Equal("line9", Row(t, 1));
    }

    [Fact]
    public void Osc_Title_And_WorkingDirectory()
    {
        var t = new TerminalEmulator(10, 3);
        string? title = null, cwd = null;
        t.TitleChanged += s => title = s;
        t.WorkingDirectoryChanged += s => cwd = s;
        t.FeedText("\x1b]0;Hello\x1b\\");
        t.FeedText("\x1b]9;9;\"C:\\Temp\"\x07");
        Assert.Equal("Hello", title);
        Assert.Equal("C:\\Temp", cwd);
    }

    [Fact]
    public void Alternate_Screen_Saves_And_Restores_Main()
    {
        var t = new TerminalEmulator(10, 3);
        t.FeedText("main");
        t.FeedText("\x1b[?1049h");
        Assert.True(t.IsAlternateScreen);
        t.FeedText("\x1b[Halt");
        Assert.Equal("alt", Row(t, 0));
        t.FeedText("\x1b[?1049l");
        Assert.False(t.IsAlternateScreen);
        Assert.Equal("main", Row(t, 0));
        Assert.Equal(4, t.CursorX);
    }

    [Fact]
    public void Cursor_Position_Report_Is_Sent_Back()
    {
        var t = new TerminalEmulator(10, 5);
        string? response = null;
        t.ResponseRequested += r => response = r;
        t.FeedText("\x1b[3;4H\x1b[6n");
        Assert.Equal("\x1b[3;4R", response);
    }

    [Fact]
    public void Wide_Characters_Take_Two_Cells()
    {
        var t = new TerminalEmulator(10, 2);
        t.FeedText("a中b");
        var cells = t.GetLine(t.ScreenTop)!.Cells;
        Assert.Equal('中', cells[1].Rune);
        Assert.True((cells[1].Flags & CellFlags.WideLeading) != 0);
        Assert.True((cells[2].Flags & CellFlags.WideTrailing) != 0);
        Assert.Equal('b', cells[3].Rune);
        Assert.Equal(4, t.CursorX);
    }

    [Fact]
    public void Cyrillic_Text_Is_Printed()
    {
        var t = new TerminalEmulator(20, 2);
        t.Feed(System.Text.Encoding.UTF8.GetBytes("Привіт, світ"));
        Assert.Equal("Привіт, світ", Row(t, 0));
    }

    [Fact]
    public void Shrinking_Rows_Keeps_Cursor_Line_Visible()
    {
        var t = new TerminalEmulator(10, 5);
        t.FeedText("1\r\n2\r\n3\r\n4\r\n5");
        t.Resize(10, 3);
        Assert.Equal(3, t.Rows);
        Assert.Equal("5", Row(t, 2));
        Assert.Equal(2, t.HistoryCount);
    }

    [Fact]
    public void Scroll_Region_And_Insert_Delete_Lines()
    {
        var t = new TerminalEmulator(5, 4);
        t.FeedText("A\r\nB\r\nC\r\nD");
        t.FeedText("\x1b[2;3r");   // поля 2..3
        t.FeedText("\x1b[2;1H\x1b[L");
        Assert.Equal("A", Row(t, 0));
        Assert.Equal("", Row(t, 1));
        Assert.Equal("B", Row(t, 2));
        Assert.Equal("D", Row(t, 3));
    }

    [Fact]
    public void Find_Locates_Text_In_History()
    {
        var t = new TerminalEmulator(20, 3);
        for (int i = 0; i < 6; i++) t.FeedText($"item {i}\r\n");
        var hit = t.Find("item 1", new BufferPoint(t.ScreenTop + 2, 0), backwards: true);
        Assert.NotNull(hit);
        Assert.Equal("item 1", t.GetText(hit!.Value.Start, hit.Value.End));
    }

    [Fact]
    public void Line_Drawing_Charset_Maps_To_Box_Characters()
    {
        var t = new TerminalEmulator(10, 2);
        t.FeedText("\x1b(0lqk\x1b(B");
        Assert.Equal("┌─┐", Row(t, 0));
    }
}
