using PsTerminal.Core.Terminal;

namespace PsTerminal.Core.Interpreter;

/// <summary>
/// ПАТЕРН INTERPRETER — «абстрактний вираз». Кожна розпізнана конструкція мови терміналу
/// (друк тексту, керуючий символ, ESC-, CSI-, OSC-послідовність) — це вираз, що вміє
/// інтерпретувати себе над контекстом — станом терміналу (<see cref="TerminalEmulator"/>).
/// </summary>
public interface IVtExpression
{
    void Interpret(TerminalEmulator context);
}

/// <summary>Термінальний вираз: друкований текст.</summary>
public sealed class PrintExpression(string text) : IVtExpression
{
    public string Text { get; } = text;
    public void Interpret(TerminalEmulator context) => context.Print(Text);
    public override string ToString() => $"Print(\"{Text}\")";
}

/// <summary>Термінальний вираз: керуючий символ C0 (BEL, BS, HT, LF, CR …).</summary>
public sealed class ControlExpression(char code) : IVtExpression
{
    public char Code { get; } = code;

    public void Interpret(TerminalEmulator context)
    {
        switch (Code)
        {
            case '\x07': context.Bell(); break;
            case '\x08': context.Backspace(); break;
            case '\x09': context.Tab(); break;
            case '\x0a':
            case '\x0b':
            case '\x0c': context.LineFeed(); break;
            case '\x0d': context.CarriageReturn(); break;
            case '\x0e': context.ShiftOut(); break;
            case '\x0f': context.ShiftIn(); break;
        }
    }

    public override string ToString() => $"Control(0x{(int)Code:X2})";
}

/// <summary>Вираз ESC-послідовності (ESC [проміжні] кінцевий).</summary>
public sealed class EscExpression(string intermediates, char final) : IVtExpression
{
    public string Intermediates { get; } = intermediates;
    public char Final { get; } = final;

    public void Interpret(TerminalEmulator context)
    {
        if (Intermediates.Length == 0)
        {
            switch (Final)
            {
                case '7': context.SaveCursor(); break;
                case '8': context.RestoreCursor(); break;
                case 'D': context.Index(); break;
                case 'E': context.NextLine(); break;
                case 'M': context.ReverseIndex(); break;
                case 'H': context.SetTabStop(); break;
                case 'c': context.FullReset(); break;
                case '=': context.Modes.ApplicationKeypad = true; break;
                case '>': context.Modes.ApplicationKeypad = false; break;
            }
            return;
        }
        switch (Intermediates[0])
        {
            case '(': context.DesignateCharset(0, Final); break;
            case ')': context.DesignateCharset(1, Final); break;
            case '#' when Final == '8': context.ScreenAlignmentTest(); break;
        }
    }

    public override string ToString() => $"Esc({Intermediates}{Final})";
}

/// <summary>Вираз OSC-послідовності (заголовок вікна, поточна тека тощо).</summary>
public sealed class OscExpression(string data) : IVtExpression
{
    public string Data { get; } = data;

    public void Interpret(TerminalEmulator context)
    {
        int sep = Data.IndexOf(';');
        var codeText = sep < 0 ? Data : Data[..sep];
        var arg = sep < 0 ? "" : Data[(sep + 1)..];
        if (!int.TryParse(codeText, out int code)) return;

        switch (code)
        {
            case 0:
            case 2:
                context.SetTitle(arg);
                break;
            case 7:
                // file://host/C:/path
                if (Uri.TryCreate(arg, UriKind.Absolute, out var uri) && uri.IsFile)
                    context.SetWorkingDirectory(uri.LocalPath);
                break;
            case 9 when arg.StartsWith("9;", StringComparison.Ordinal):
                context.SetWorkingDirectory(arg[2..].Trim().Trim('"'));
                break;
        }
    }

    public override string ToString() => $"Osc({Data})";
}

/// <summary>Нетермінальний вираз: CSI-послідовність з параметрами.</summary>
public abstract class CsiExpression(char privateMarker, string intermediates, char final, CsiParameters parameters) : IVtExpression
{
    public char PrivateMarker { get; } = privateMarker;
    public string Intermediates { get; } = intermediates;
    public char Final { get; } = final;
    public CsiParameters Parameters { get; } = parameters;

    public abstract void Interpret(TerminalEmulator context);

    public override string ToString() =>
        $"{GetType().Name}(CSI {(PrivateMarker == '\0' ? "" : PrivateMarker.ToString())}{Parameters}{Intermediates}{Final})";
}

/// <summary>Переміщення курсора: CUU, CUD, CUF, CUB, CNL, CPL, CHA, CUP, VPA, VPR, HPA, HPR.</summary>
public sealed class CursorExpression(char final, CsiParameters p) : CsiExpression('\0', "", final, p)
{
    public override void Interpret(TerminalEmulator context)
    {
        var p = Parameters;
        switch (Final)
        {
            case 'A': context.CursorUp(p.Count1(0)); break;
            case 'B': context.CursorDown(p.Count1(0)); break;
            case 'e': context.CursorDown(p.Count1(0)); break;
            case 'C': context.CursorForward(p.Count1(0)); break;
            case 'a': context.CursorForward(p.Count1(0)); break;
            case 'D': context.CursorBackward(p.Count1(0)); break;
            case 'E': context.CursorDown(p.Count1(0)); context.CarriageReturn(); break;
            case 'F': context.CursorUp(p.Count1(0)); context.CarriageReturn(); break;
            case 'G':
            case '`': context.CursorToColumn(p.Count1(0)); break;
            case 'd': context.CursorToRow(p.Count1(0)); break;
            case 'H':
            case 'f': context.CursorPosition(p.Count1(0), p.Count1(1)); break;
        }
    }
}

/// <summary>Стирання: ED (J), EL (K), ECH (X).</summary>
public sealed class EraseExpression(char privateMarker, char final, CsiParameters p) : CsiExpression(privateMarker, "", final, p)
{
    public override void Interpret(TerminalEmulator context)
    {
        switch (Final)
        {
            case 'J': context.EraseInDisplay(Parameters.Get(0, 0)); break;
            case 'K': context.EraseInLine(Parameters.Get(0, 0)); break;
            case 'X': context.EraseCharacters(Parameters.Count1(0)); break;
        }
    }
}

/// <summary>Редагування: ICH (@), DCH (P), IL (L), DL (M), REP (b).</summary>
public sealed class EditExpression(char final, CsiParameters p) : CsiExpression('\0', "", final, p)
{
    public override void Interpret(TerminalEmulator context)
    {
        int n = Parameters.Count1(0);
        switch (Final)
        {
            case '@': context.InsertCharacters(n); break;
            case 'P': context.DeleteCharacters(n); break;
            case 'L': context.InsertLines(n); break;
            case 'M': context.DeleteLines(n); break;
            case 'b': context.RepeatLastCharacter(n); break;
        }
    }
}

/// <summary>Прокрутка: SU (S), SD (T) і поля прокрутки DECSTBM (r).</summary>
public sealed class ScrollExpression(char final, CsiParameters p) : CsiExpression('\0', "", final, p)
{
    public override void Interpret(TerminalEmulator context)
    {
        switch (Final)
        {
            case 'S': context.ScrollUp(Parameters.Count1(0)); break;
            case 'T': context.ScrollDown(Parameters.Count1(0)); break;
            case 'r': context.SetScrollRegion(Parameters.Get(0, 0), Parameters.Get(1, 0)); break;
        }
    }
}

/// <summary>Табуляція: CHT (I), CBT (Z), TBC (g).</summary>
public sealed class TabExpression(char final, CsiParameters p) : CsiExpression('\0', "", final, p)
{
    public override void Interpret(TerminalEmulator context)
    {
        switch (Final)
        {
            case 'I': for (int i = 0; i < Parameters.Count1(0); i++) context.Tab(); break;
            case 'Z': context.BackTab(Parameters.Count1(0)); break;
            case 'g': context.ClearTabStop(Parameters.Get(0, 0)); break;
        }
    }
}

/// <summary>Режими: SM/RM (CSI n h/l) і DECSET/DECRST (CSI ? n h/l).</summary>
public sealed class ModeExpression(char privateMarker, char final, CsiParameters p) : CsiExpression(privateMarker, "", final, p)
{
    public override void Interpret(TerminalEmulator context)
    {
        bool enable = Final == 'h';
        bool dec = PrivateMarker == '?';
        foreach (var group in Parameters.Groups)
        {
            if (group[0] >= 0) context.SetMode(group[0], dec, enable);
        }
    }
}

/// <summary>Звіти пристрою: DA (c), DSR (n), DECRQM ($p).</summary>
public sealed class DeviceReportExpression(char privateMarker, string intermediates, char final, CsiParameters p)
    : CsiExpression(privateMarker, intermediates, final, p)
{
    public override void Interpret(TerminalEmulator context)
    {
        switch (Final)
        {
            case 'c' when PrivateMarker == '\0' && Parameters.Get(0, 0) == 0:
                context.Respond("\x1b[?62;22c");
                break;
            case 'c' when PrivateMarker == '>':
                context.Respond("\x1b[>0;10;1c");
                break;
            case 'n':
                context.ReportStatus(Parameters.Get(0, 0), PrivateMarker == '?');
                break;
            case 'p' when Intermediates == "$":
                context.ReportMode(Parameters.Get(0, 0), PrivateMarker == '?');
                break;
        }
    }
}

/// <summary>Форма курсора DECSCUSR (CSI n SP q).</summary>
public sealed class CursorStyleExpression(CsiParameters p) : CsiExpression('\0', " ", 'q', p)
{
    public override void Interpret(TerminalEmulator context) => context.SetCursorShape(Parameters.Get(0, 0));
}

/// <summary>Збереження/відновлення курсора SCOSC/SCORC (CSI s / CSI u).</summary>
public sealed class SaveRestoreCursorExpression(char final, CsiParameters p) : CsiExpression('\0', "", final, p)
{
    public override void Interpret(TerminalEmulator context)
    {
        if (Final == 's') context.SaveCursor();
        else context.RestoreCursor();
    }
}

/// <summary>М'яке скидання DECSTR (CSI ! p).</summary>
public sealed class SoftResetExpression() : CsiExpression('\0', "!", 'p', CsiParameters.Empty)
{
    public override void Interpret(TerminalEmulator context) => context.SoftReset();
}

/// <summary>Нерозпізнана або непотрібна послідовність — ігнорується.</summary>
public sealed class IgnoredCsiExpression(char privateMarker, string intermediates, char final, CsiParameters p)
    : CsiExpression(privateMarker, intermediates, final, p)
{
    public override void Interpret(TerminalEmulator context)
    {
    }
}
