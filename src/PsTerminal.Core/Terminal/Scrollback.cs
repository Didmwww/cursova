namespace PsTerminal.Core.Terminal;

/// <summary>
/// Кільцевий буфер історії прокрутки. Рядки, що вийшли за верх екрана, потрапляють сюди.
/// <see cref="Dropped"/> — скільки рядків уже витіснено; разом з індексом дає «абсолютний» номер рядка,
/// який не змінюється при прокручуванні (потрібно для виділення і пошуку).
/// </summary>
public sealed class Scrollback
{
    private TerminalLine[] _items;
    private int _start;

    public Scrollback(int capacity)
    {
        _items = new TerminalLine[Math.Max(capacity, 0)];
    }

    public int Capacity => _items.Length;
    public int Count { get; private set; }
    public long Dropped { get; private set; }

    public TerminalLine this[int index] => _items[(_start + index) % _items.Length];

    /// <summary>Додає рядок; повертає витіснений найстаріший рядок (для повторного використання) або null.</summary>
    public TerminalLine? Push(TerminalLine line)
    {
        if (_items.Length == 0)
        {
            Dropped++;
            return line;
        }
        if (Count < _items.Length)
        {
            _items[(_start + Count) % _items.Length] = line;
            Count++;
            return null;
        }
        var evicted = _items[_start];
        _items[_start] = line;
        _start = (_start + 1) % _items.Length;
        Dropped++;
        return evicted;
    }

    public void Clear()
    {
        Dropped += Count;
        Array.Clear(_items);
        _start = 0;
        Count = 0;
    }

    public void SetCapacity(int capacity)
    {
        capacity = Math.Max(capacity, 0);
        if (capacity == _items.Length) return;
        int keep = Math.Min(Count, capacity);
        var items = new TerminalLine[capacity];
        for (int i = 0; i < keep; i++)
            items[i] = this[Count - keep + i];
        Dropped += Count - keep;
        _items = items;
        _start = 0;
        Count = keep;
    }
}
