using PsTerminal.Core.Terminal;

namespace PsTerminal.Core.Interpreter;

/// <summary>
/// Нетермінальний вираз SGR (CSI … m) — складається з послідовності термів-атрибутів:
/// «скинути», «жирний», «колір тексту = 256-кольоровий індекс», «колір фону = RGB» тощо.
/// Інтерпретація = застосувати всі терми до поточного стилю тексту.
/// </summary>
public sealed class SgrExpression : CsiExpression
{
    public SgrExpression(CsiParameters parameters) : base('\0', "", 'm', parameters)
    {
        Terms = ParseTerms(parameters);
    }

    public IReadOnlyList<ISgrTerm> Terms { get; }

    public override void Interpret(TerminalEmulator context)
    {
        ref var style = ref context.CurrentStyle;
        foreach (var term in Terms) term.Apply(ref style);
    }

    internal static List<ISgrTerm> ParseTerms(CsiParameters p)
    {
        var terms = new List<ISgrTerm>();
        if (p.Count == 0)
        {
            terms.Add(ResetTerm.Instance);
            return terms;
        }

        for (int i = 0; i < p.Count; i++)
        {
            var g = p.Group(i);
            int code = g[0] < 0 ? 0 : g[0];
            switch (code)
            {
                case 0: terms.Add(ResetTerm.Instance); break;
                case 1: terms.Add(new SetFlagTerm(CellFlags.Bold)); break;
                case 2: terms.Add(new SetFlagTerm(CellFlags.Dim)); break;
                case 3: terms.Add(new SetFlagTerm(CellFlags.Italic)); break;
                case 4:
                    if (g.Length > 1 && g[1] == 0) terms.Add(new ClearFlagTerm(CellFlags.Underline | CellFlags.DoubleUnderline));
                    else if (g.Length > 1 && g[1] == 2) terms.Add(new SetFlagTerm(CellFlags.DoubleUnderline));
                    else terms.Add(new SetFlagTerm(CellFlags.Underline));
                    break;
                case 5:
                case 6: terms.Add(new SetFlagTerm(CellFlags.Blink)); break;
                case 7: terms.Add(new SetFlagTerm(CellFlags.Inverse)); break;
                case 8: terms.Add(new SetFlagTerm(CellFlags.Hidden)); break;
                case 9: terms.Add(new SetFlagTerm(CellFlags.Strikethrough)); break;
                case 21: terms.Add(new SetFlagTerm(CellFlags.DoubleUnderline)); break;
                case 22: terms.Add(new ClearFlagTerm(CellFlags.Bold | CellFlags.Dim)); break;
                case 23: terms.Add(new ClearFlagTerm(CellFlags.Italic)); break;
                case 24: terms.Add(new ClearFlagTerm(CellFlags.Underline | CellFlags.DoubleUnderline)); break;
                case 25: terms.Add(new ClearFlagTerm(CellFlags.Blink)); break;
                case 27: terms.Add(new ClearFlagTerm(CellFlags.Inverse)); break;
                case 28: terms.Add(new ClearFlagTerm(CellFlags.Hidden)); break;
                case 29: terms.Add(new ClearFlagTerm(CellFlags.Strikethrough)); break;
                case 53: terms.Add(new SetFlagTerm(CellFlags.Overline)); break;
                case 55: terms.Add(new ClearFlagTerm(CellFlags.Overline)); break;
                case >= 30 and <= 37: terms.Add(new ForegroundTerm(TermColor.FromIndex(code - 30))); break;
                case 39: terms.Add(new ForegroundTerm(TermColor.Default)); break;
                case >= 40 and <= 47: terms.Add(new BackgroundTerm(TermColor.FromIndex(code - 40))); break;
                case 49: terms.Add(new BackgroundTerm(TermColor.Default)); break;
                case >= 90 and <= 97: terms.Add(new ForegroundTerm(TermColor.FromIndex(code - 90 + 8))); break;
                case >= 100 and <= 107: terms.Add(new BackgroundTerm(TermColor.FromIndex(code - 100 + 8))); break;
                case 38:
                case 48:
                case 58:
                {
                    TermColor? color;
                    if (g.Length > 1)
                    {
                        color = ParseExtendedColon(g); // 38:2::r:g:b або 38:5:n
                    }
                    else
                    {
                        color = ParseExtendedSemicolon(p, ref i); // 38;2;r;g;b або 38;5;n
                    }
                    if (color is { } c)
                    {
                        if (code == 38) terms.Add(new ForegroundTerm(c));
                        else if (code == 48) terms.Add(new BackgroundTerm(c));
                        // 58 — колір підкреслення, не підтримується (але параметри поглинаємо).
                    }
                    break;
                }
            }
        }
        return terms;
    }

    private static TermColor? ParseExtendedColon(int[] g)
    {
        int mode = g[1];
        if (mode == 5 && g.Length >= 3) return TermColor.FromIndex(Clamp(g[2]));
        if (mode == 2)
        {
            if (g.Length >= 6) return TermColor.FromRgb(Clamp(g[3]), Clamp(g[4]), Clamp(g[5]));
            if (g.Length == 5) return TermColor.FromRgb(Clamp(g[2]), Clamp(g[3]), Clamp(g[4]));
        }
        return null;
    }

    private static TermColor? ParseExtendedSemicolon(CsiParameters p, ref int i)
    {
        int mode = p.Get(i + 1, -1);
        if (mode == 5)
        {
            var c = TermColor.FromIndex(Clamp(p.Get(i + 2, 0)));
            i += 2;
            return c;
        }
        if (mode == 2)
        {
            var c = TermColor.FromRgb(Clamp(p.Get(i + 2, 0)), Clamp(p.Get(i + 3, 0)), Clamp(p.Get(i + 4, 0)));
            i += 4;
            return c;
        }
        i = p.Count; // невідомий формат — решту параметрів пропускаємо
        return null;
    }

    private static byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);
}

/// <summary>Терм SGR — один атрибут тексту.</summary>
public interface ISgrTerm
{
    void Apply(ref TextStyle style);
}

public sealed class ResetTerm : ISgrTerm
{
    public static readonly ResetTerm Instance = new();
    public void Apply(ref TextStyle style) => style = TextStyle.Default;
}

public sealed class SetFlagTerm(CellFlags flag) : ISgrTerm
{
    public CellFlags Flag { get; } = flag;
    public void Apply(ref TextStyle style) => style.Flags |= Flag;
}

public sealed class ClearFlagTerm(CellFlags flags) : ISgrTerm
{
    public CellFlags Flags { get; } = flags;
    public void Apply(ref TextStyle style) => style.Flags &= ~Flags;
}

public sealed class ForegroundTerm(TermColor color) : ISgrTerm
{
    public TermColor Color { get; } = color;
    public void Apply(ref TextStyle style) => style.Foreground = Color;
}

public sealed class BackgroundTerm(TermColor color) : ISgrTerm
{
    public TermColor Color { get; } = color;
    public void Apply(ref TextStyle style) => style.Background = Color;
}
