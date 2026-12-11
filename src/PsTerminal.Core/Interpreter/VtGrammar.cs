namespace PsTerminal.Core.Interpreter;

/// <summary>
/// «Граматика» мови терміналу: за кінцевим символом, приватним маркером і проміжними байтами
/// визначає, яким виразом є послідовність.
/// </summary>
public static class VtGrammar
{
    public static IVtExpression CreateEsc(string intermediates, char final) => new EscExpression(intermediates, final);

    public static IVtExpression CreateCsi(char privateMarker, string intermediates, char final, CsiParameters p)
    {
        if (intermediates.Length == 0)
        {
            if (privateMarker == '\0')
            {
                switch (final)
                {
                    case 'A' or 'B' or 'C' or 'D' or 'E' or 'F' or 'G' or 'H' or 'f' or 'd' or 'e' or 'a' or '`':
                        return new CursorExpression(final, p);
                    case 'J' or 'K' or 'X':
                        return new EraseExpression(privateMarker, final, p);
                    case '@' or 'P' or 'L' or 'M' or 'b':
                        return new EditExpression(final, p);
                    case 'S' or 'T' or 'r':
                        return new ScrollExpression(final, p);
                    case 'I' or 'Z' or 'g':
                        return new TabExpression(final, p);
                    case 'h' or 'l':
                        return new ModeExpression(privateMarker, final, p);
                    case 'm':
                        return new SgrExpression(p);
                    case 'c' or 'n':
                        return new DeviceReportExpression(privateMarker, intermediates, final, p);
                    case 's' when p.Count == 0:
                    case 'u' when p.Count == 0:
                        return new SaveRestoreCursorExpression(final, p);
                }
            }
            else if (privateMarker == '?')
            {
                switch (final)
                {
                    case 'h' or 'l': return new ModeExpression(privateMarker, final, p);
                    case 'J' or 'K': return new EraseExpression(privateMarker, final, p);
                    case 'n': return new DeviceReportExpression(privateMarker, intermediates, final, p);
                }
            }
            else if (privateMarker == '>' && final == 'c')
            {
                return new DeviceReportExpression(privateMarker, intermediates, final, p);
            }
        }
        else if (intermediates == " " && final == 'q' && privateMarker == '\0')
        {
            return new CursorStyleExpression(p);
        }
        else if (intermediates == "!" && final == 'p')
        {
            return new SoftResetExpression();
        }
        else if (intermediates == "$" && final == 'p')
        {
            return new DeviceReportExpression(privateMarker, intermediates, final, p);
        }

        return new IgnoredCsiExpression(privateMarker, intermediates, final, p);
    }
}
