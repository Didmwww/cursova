using System.Windows;
using System.Windows.Media;
using PsTerminal.App.Settings;

namespace PsTerminal.App.Strategies;

/// <summary>
/// ПАТЕРН STRATEGY — спосіб малювання курсора. Рендерер терміналу не знає, який курсор
/// вибрав користувач (або запросила програма через DECSCUSR) — він лише викликає стратегію.
/// </summary>
public interface ICursorStyleStrategy
{
    string DisplayName { get; }

    /// <summary>true — курсор зафарбовує всю клітинку, і символ під ним малюється інверсним кольором.</summary>
    bool InvertsCell(bool focused);

    void Draw(DrawingContext dc, Rect cell, Brush brush, double thickness, bool focused);
}

public abstract class CursorStrategyBase : ICursorStyleStrategy
{
    public abstract string DisplayName { get; }
    public virtual bool InvertsCell(bool focused) => false;

    public void Draw(DrawingContext dc, Rect cell, Brush brush, double thickness, bool focused)
    {
        if (!focused)
        {
            // Неактивне вікно: як у більшості терміналів — порожній прямокутник.
            var pen = new Pen(brush, thickness);
            double h = thickness / 2;
            dc.DrawRectangle(null, pen, new Rect(cell.X + h, cell.Y + h, Math.Max(0, cell.Width - thickness), Math.Max(0, cell.Height - thickness)));
            return;
        }
        DrawFocused(dc, cell, brush, thickness);
    }

    protected abstract void DrawFocused(DrawingContext dc, Rect cell, Brush brush, double thickness);
}

public sealed class BlockCursorStrategy : CursorStrategyBase
{
    public override string DisplayName => "Блок █";
    public override bool InvertsCell(bool focused) => focused;

    protected override void DrawFocused(DrawingContext dc, Rect cell, Brush brush, double thickness)
    {
        // Фон клітинки вже зафарбований рендерером (InvertsCell), додатково нічого не потрібно.
    }
}

public sealed class BarCursorStrategy : CursorStrategyBase
{
    public override string DisplayName => "Вертикальна риска ▏";

    protected override void DrawFocused(DrawingContext dc, Rect cell, Brush brush, double thickness) =>
        dc.DrawRectangle(brush, null, new Rect(cell.X, cell.Y, Math.Max(thickness * 2, 1), cell.Height));
}

public sealed class UnderlineCursorStrategy : CursorStrategyBase
{
    public override string DisplayName => "Підкреслення ▁";

    protected override void DrawFocused(DrawingContext dc, Rect cell, Brush brush, double thickness)
    {
        double h = Math.Max(thickness * 2, 2);
        dc.DrawRectangle(brush, null, new Rect(cell.X, cell.Bottom - h, cell.Width, h));
    }
}

public sealed class HollowBoxCursorStrategy : CursorStrategyBase
{
    public override string DisplayName => "Порожній блок ▯";

    protected override void DrawFocused(DrawingContext dc, Rect cell, Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        double h = thickness / 2;
        dc.DrawRectangle(null, pen, new Rect(cell.X + h, cell.Y + h, Math.Max(0, cell.Width - thickness), Math.Max(0, cell.Height - thickness)));
    }
}

public static class CursorStrategies
{
    public static ICursorStyleStrategy FromSettings(CursorStyleKind kind) => kind switch
    {
        CursorStyleKind.Block => new BlockCursorStrategy(),
        CursorStyleKind.Underline => new UnderlineCursorStrategy(),
        CursorStyleKind.HollowBox => new HollowBoxCursorStrategy(),
        _ => new BarCursorStrategy(),
    };

    /// <summary>Стратегія, яку запросила програма через DECSCUSR (1–6); 0 — null (за налаштуваннями).</summary>
    public static ICursorStyleStrategy? FromDecscusr(int shape) => shape switch
    {
        1 or 2 => new BlockCursorStrategy(),
        3 or 4 => new UnderlineCursorStrategy(),
        5 or 6 => new BarCursorStrategy(),
        _ => null,
    };
}
