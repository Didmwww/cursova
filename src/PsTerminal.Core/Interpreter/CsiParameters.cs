namespace PsTerminal.Core.Interpreter;

/// <summary>
/// Параметри CSI-послідовності. Кожна група — основне значення і підпараметри, розділені «:»
/// (наприклад 38:2::255:0:0). Значення -1 означає «параметр пропущено».
/// </summary>
public sealed class CsiParameters
{
    public static readonly CsiParameters Empty = new([]);

    private readonly int[][] _groups;

    public CsiParameters(int[][] groups) => _groups = groups;

    public int Count => _groups.Length;
    public IReadOnlyList<int[]> Groups => _groups;

    public int[] Group(int index) => index < _groups.Length ? _groups[index] : [-1];

    /// <summary>Значення параметра або <paramref name="defaultValue"/>, якщо його немає.</summary>
    public int Get(int index, int defaultValue)
    {
        if (index >= _groups.Length) return defaultValue;
        int v = _groups[index][0];
        return v < 0 ? defaultValue : v;
    }

    /// <summary>Для лічильників, де 0 і пропуск означають 1 (CUU, CUD, IL, DL …).</summary>
    public int Count1(int index)
    {
        int v = Get(index, 1);
        return v <= 0 ? 1 : v;
    }

    public override string ToString() =>
        string.Join(';', _groups.Select(g => string.Join(':', g.Select(v => v < 0 ? "" : v.ToString()))));
}
