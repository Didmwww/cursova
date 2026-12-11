using System.Text;
using System.Text.Json;

namespace PsTerminal.Core.Theming;

/// <summary>Синтаксичні конструкції PowerShell, кольори яких можна налаштувати (імена — як у PSReadLine).</summary>
public enum SyntaxToken
{
    Command,
    Parameter,
    String,
    Variable,
    Number,
    Operator,
    Keyword,
    Type,
    Member,
    Comment,
    Default,
    Error,
    ContinuationPrompt,
    Emphasis,
    Selection,
}

/// <summary>Колір синтаксичної конструкції: індекс ANSI-палітри (змінюється разом з темою) або фіксований RGB.</summary>
public readonly record struct SyntaxColor(int AnsiIndex, RgbColor? Rgb)
{
    public static SyntaxColor Ansi(int index) => new(index, null);
    public static SyntaxColor FromRgb(RgbColor rgb) => new(-1, rgb);

    public RgbColor Resolve(ColorPalette palette) => Rgb ?? palette[AnsiIndex];

    /// <summary>Параметри SGR для кольору тексту або фону.</summary>
    public string ToSgr(bool background)
    {
        if (Rgb is { } c) return $"{(background ? 48 : 38)};2;{c.R};{c.G};{c.B}";
        int i = AnsiIndex;
        int baseCode = background ? (i < 8 ? 40 : 100) : (i < 8 ? 30 : 90);
        return (baseCode + (i % 8)).ToString();
    }
}

/// <summary>Продукт абстрактної фабрики №2: кольорова схема синтаксису PowerShell.</summary>
public sealed class SyntaxColorScheme
{
    private readonly Dictionary<SyntaxToken, SyntaxColor> _colors;

    public SyntaxColorScheme(IDictionary<SyntaxToken, SyntaxColor> colors)
    {
        _colors = new Dictionary<SyntaxToken, SyntaxColor>(colors);
    }

    public SyntaxColor this[SyntaxToken token] => _colors.TryGetValue(token, out var c) ? c : SyntaxColor.Ansi(7);

    public IReadOnlyDictionary<SyntaxToken, SyntaxColor> Colors => _colors;

    /// <summary>Нова схема з перевизначеними кольорами (налаштування користувача "#RRGGBB").</summary>
    public SyntaxColorScheme WithOverrides(IReadOnlyDictionary<string, string>? overrides)
    {
        var result = new Dictionary<SyntaxToken, SyntaxColor>(_colors);
        if (overrides != null)
        {
            foreach (var (name, hex) in overrides)
            {
                if (Enum.TryParse<SyntaxToken>(name, true, out var token) && RgbColor.TryParse(hex, out var rgb))
                    result[token] = SyntaxColor.FromRgb(rgb);
            }
        }
        return new SyntaxColorScheme(result);
    }

    /// <summary>
    /// Escape-послідовність для Set-PSReadLineOption -Colors. Для виділення задається фон,
    /// а колір тексту підбирається контрастним.
    /// </summary>
    public string ToEscapeSequence(SyntaxToken token, ColorPalette palette)
    {
        var color = this[token];
        if (token == SyntaxToken.Selection)
        {
            var bg = color.Resolve(palette);
            string fg = bg.Luminance > 0.5 ? "30" : "97";
            return $"\u001b[{fg};{color.ToSgr(background: true)}m";
        }
        return $"\u001b[{color.ToSgr(background: false)}m";
    }

    /// <summary>JSON-файл, який читає скрипт ініціалізації PowerShell у кожній сесії.</summary>
    public string ToPsReadLineJson(ColorPalette palette)
    {
        var map = new SortedDictionary<string, string>();
        foreach (var token in Enum.GetValues<SyntaxToken>())
            map[token.ToString()] = ToEscapeSequence(token, palette);
        return JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true });
    }

    public static string DisplayName(SyntaxToken token) => token switch
    {
        SyntaxToken.Command => "Команда (Get-ChildItem)",
        SyntaxToken.Parameter => "Параметр (-Path)",
        SyntaxToken.String => "Рядок ('текст')",
        SyntaxToken.Variable => "Змінна ($x)",
        SyntaxToken.Number => "Число (42)",
        SyntaxToken.Operator => "Оператор (-eq, |, =)",
        SyntaxToken.Keyword => "Ключове слово (if, foreach)",
        SyntaxToken.Type => "Тип ([int])",
        SyntaxToken.Member => "Член (.Length)",
        SyntaxToken.Comment => "Коментар (# …)",
        SyntaxToken.Default => "Звичайний текст",
        SyntaxToken.Error => "Помилка",
        SyntaxToken.ContinuationPrompt => "Запрошення продовження (>>)",
        SyntaxToken.Emphasis => "Акцент (збіги пошуку)",
        SyntaxToken.Selection => "Виділення в рядку вводу",
        _ => token.ToString(),
    };
}
