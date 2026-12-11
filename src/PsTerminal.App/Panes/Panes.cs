using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PsTerminal.App.TerminalView;

namespace PsTerminal.App.Panes;

public enum FocusDirection { Left, Right, Up, Down }

public enum SplitDirection
{
    /// <summary>Нова панель праворуч (вертикальний роздільник).</summary>
    Right,
    /// <summary>Нова панель знизу (горизонтальний роздільник).</summary>
    Down,
    /// <summary>Напрямок за пропорціями поточної панелі.</summary>
    Auto,
}

/// <summary>Вузол дерева панелей вкладки: або термінал, або розділення на дві частини.</summary>
public abstract class PaneNode
{
    public SplitPane? Parent { get; internal set; }
    public abstract FrameworkElement BuildElement();
    public abstract IEnumerable<TerminalPane> Leaves();

    protected static void Detach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel: panel.Children.Remove(element); break;
            case Decorator decorator: decorator.Child = null; break;
            case ContentControl content: content.Content = null; break;
        }
    }
}

/// <summary>Лист дерева — одна панель терміналу.</summary>
public sealed class TerminalPane : PaneNode
{
    public TerminalPane(TerminalControl terminal)
    {
        Terminal = terminal;
        Frame = new Border { Child = terminal, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent };
    }

    public TerminalControl Terminal { get; }
    public Border Frame { get; }

    public override FrameworkElement BuildElement()
    {
        Detach(Frame);
        return Frame;
    }

    public override IEnumerable<TerminalPane> Leaves()
    {
        yield return this;
    }

    public void SetHighlighted(bool highlighted)
    {
        if (highlighted) Frame.SetResourceReference(Border.BorderBrushProperty, "Chrome.Accent");
        else Frame.BorderBrush = Brushes.Transparent;
    }
}

/// <summary>Розділення: дві панелі поруч або одна над одною з роздільником, який можна тягнути.</summary>
public sealed class SplitPane : PaneNode
{
    private Grid? _grid;
    private double _firstWeight = 1;
    private double _secondWeight = 1;

    public SplitPane(Orientation orientation, PaneNode first, PaneNode second)
    {
        Orientation = orientation;
        First = first;
        Second = second;
        first.Parent = this;
        second.Parent = this;
    }

    /// <summary>Horizontal — панелі поруч; Vertical — одна над одною.</summary>
    public Orientation Orientation { get; }
    public PaneNode First { get; private set; }
    public PaneNode Second { get; private set; }

    public void Replace(PaneNode oldChild, PaneNode newChild)
    {
        if (First == oldChild) First = newChild;
        else if (Second == oldChild) Second = newChild;
        else return;
        newChild.Parent = this;
    }

    public override IEnumerable<TerminalPane> Leaves() => First.Leaves().Concat(Second.Leaves());

    public override FrameworkElement BuildElement()
    {
        SaveWeights();
        var grid = new Grid();
        var a = First.BuildElement();
        var b = Second.BuildElement();
        var splitter = new GridSplitter
        {
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ShowsPreview = false,
        };
        splitter.SetResourceReference(Control.BackgroundProperty, "Chrome.Border");

        if (Orientation == Orientation.Horizontal)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_firstWeight, GridUnitType.Star), MinWidth = 60 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_secondWeight, GridUnitType.Star), MinWidth = 60 });
            splitter.ResizeDirection = GridResizeDirection.Columns;
            Grid.SetColumn(a, 0);
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(b, 2);
        }
        else
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_firstWeight, GridUnitType.Star), MinHeight = 40 });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(4) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_secondWeight, GridUnitType.Star), MinHeight = 40 });
            splitter.ResizeDirection = GridResizeDirection.Rows;
            Grid.SetRow(a, 0);
            Grid.SetRow(splitter, 1);
            Grid.SetRow(b, 2);
        }
        grid.Children.Add(a);
        grid.Children.Add(splitter);
        grid.Children.Add(b);
        _grid = grid;
        return grid;
    }

    private void SaveWeights()
    {
        if (_grid is null) return;
        double first, second;
        if (Orientation == Orientation.Horizontal && _grid.ColumnDefinitions.Count == 3)
        {
            first = _grid.ColumnDefinitions[0].ActualWidth;
            second = _grid.ColumnDefinitions[2].ActualWidth;
        }
        else if (_grid.RowDefinitions.Count == 3)
        {
            first = _grid.RowDefinitions[0].ActualHeight;
            second = _grid.RowDefinitions[2].ActualHeight;
        }
        else return;
        if (first > 0 && second > 0)
        {
            _firstWeight = first;
            _secondWeight = second;
        }
    }
}

/// <summary>Вкладка: дерево панелей і активна панель.</summary>
public sealed class TerminalTab : INotifyPropertyChanged
{
    private bool _isActive;

    public TerminalTab(TerminalPane first)
    {
        Root = first;
        ActivePane = first;
        Host = new Border();
        Rebuild();
    }

    public PaneNode Root { get; private set; }
    public TerminalPane ActivePane { get; private set; }
    public Border Host { get; }
    public string Title => ActivePane.Terminal.Title;
    public string? ToolTip => ActivePane.Terminal.WorkingDirectory;
    public IEnumerable<TerminalPane> Panes => Root.Leaves();
    public int PaneCount => Root.Leaves().Count();

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void NotifyTitleChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ToolTip));
    }

    public void SetActivePane(TerminalPane pane)
    {
        ActivePane = pane;
        UpdateHighlights();
        NotifyTitleChanged();
    }

    public void Split(TerminalPane target, Orientation orientation, TerminalPane newPane)
    {
        var parent = target.Parent;
        var split = new SplitPane(orientation, target, newPane);
        if (parent is null)
        {
            Root = split;
            split.Parent = null;
        }
        else
        {
            parent.Replace(target, split);
        }
        Rebuild();
        SetActivePane(newPane);
    }

    /// <summary>Прибрати панель. Повертає true, якщо у вкладці не лишилося панелей.</summary>
    public bool Remove(TerminalPane pane)
    {
        var parent = pane.Parent;
        if (parent is null) return true;
        var sibling = parent.First == pane ? parent.Second : parent.First;
        var grand = parent.Parent;
        if (grand is null)
        {
            Root = sibling;
            sibling.Parent = null;
        }
        else
        {
            grand.Replace(parent, sibling);
        }
        pane.Parent = null;
        Rebuild();
        if (ActivePane == pane) SetActivePane(sibling.Leaves().First());
        else UpdateHighlights();
        return false;
    }

    /// <summary>Сусідня панель у заданому напрямку (за геометрією на екрані).</summary>
    public TerminalPane? FindNeighbor(TerminalPane from, FocusDirection direction)
    {
        if (!Host.IsVisible) return null;
        Rect Bounds(TerminalPane p) => p.Frame.TransformToAncestor(Host).TransformBounds(new Rect(p.Frame.RenderSize));
        var origin = Bounds(from);
        TerminalPane? best = null;
        double bestDistance = double.MaxValue;
        foreach (var pane in Panes)
        {
            if (pane == from) continue;
            var r = Bounds(pane);
            bool ok = direction switch
            {
                FocusDirection.Left => r.Right <= origin.Left + 2 && Overlaps(r.Top, r.Bottom, origin.Top, origin.Bottom),
                FocusDirection.Right => r.Left >= origin.Right - 2 && Overlaps(r.Top, r.Bottom, origin.Top, origin.Bottom),
                FocusDirection.Up => r.Bottom <= origin.Top + 2 && Overlaps(r.Left, r.Right, origin.Left, origin.Right),
                _ => r.Top >= origin.Bottom - 2 && Overlaps(r.Left, r.Right, origin.Left, origin.Right),
            };
            if (!ok) continue;
            double d = (Center(r) - Center(origin)).Length;
            if (d < bestDistance)
            {
                bestDistance = d;
                best = pane;
            }
        }
        return best;
    }

    private static bool Overlaps(double a1, double a2, double b1, double b2) => a1 < b2 - 1 && b1 < a2 - 1;
    private static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private void Rebuild()
    {
        Host.Child = null;
        Host.Child = Root.BuildElement();
        UpdateHighlights();
    }

    private void UpdateHighlights()
    {
        bool multiple = PaneCount > 1;
        foreach (var pane in Panes) pane.SetHighlighted(multiple && pane == ActivePane);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
