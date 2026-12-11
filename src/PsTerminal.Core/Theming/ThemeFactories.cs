namespace PsTerminal.Core.Theming;

/// <summary>
/// ПАТЕРН ABSTRACT FACTORY. Тема — це СІМЕЙСТВО узгоджених об'єктів: палітра терміналу,
/// кольори синтаксису PowerShell і стиль вікна. Кожна конкретна фабрика створює продукти,
/// які гарантовано пасують один одному (наприклад, у світлій темі «число» не буде білим на білому,
/// а вкладки будуть світлими). Клієнтський код працює лише з цим інтерфейсом.
/// </summary>
public interface ITerminalThemeFactory
{
    string Id { get; }
    string DisplayName { get; }
    ColorPalette CreatePalette();
    SyntaxColorScheme CreateSyntaxScheme();
    ChromeStyle CreateChromeStyle();
}

/// <summary>Спільна база: зручне створення палітри з рядків "#RRGGBB".</summary>
public abstract class ThemeFactoryBase : ITerminalThemeFactory
{
    public abstract string Id { get; }
    public abstract string DisplayName { get; }
    public abstract ColorPalette CreatePalette();
    public abstract SyntaxColorScheme CreateSyntaxScheme();
    public abstract ChromeStyle CreateChromeStyle();

    protected static ColorPalette Palette(string fg, string bg, string cursor, string selection, params string[] ansi) =>
        new(ansi.Select(RgbColor.Parse).ToArray(), RgbColor.Parse(fg), RgbColor.Parse(bg), RgbColor.Parse(cursor), RgbColor.Parse(selection));

    protected static RgbColor C(string hex) => RgbColor.Parse(hex);

    /// <summary>Кольори синтаксису за замовчуванням PSReadLine (через індекси ANSI-палітри).</summary>
    protected static SyntaxColorScheme PsReadLineDefaults() => new(new Dictionary<SyntaxToken, SyntaxColor>
    {
        [SyntaxToken.Command] = SyntaxColor.Ansi(11),
        [SyntaxToken.Parameter] = SyntaxColor.Ansi(8),
        [SyntaxToken.String] = SyntaxColor.Ansi(6),
        [SyntaxToken.Variable] = SyntaxColor.Ansi(10),
        [SyntaxToken.Number] = SyntaxColor.Ansi(15),
        [SyntaxToken.Operator] = SyntaxColor.Ansi(8),
        [SyntaxToken.Keyword] = SyntaxColor.Ansi(10),
        [SyntaxToken.Type] = SyntaxColor.Ansi(7),
        [SyntaxToken.Member] = SyntaxColor.Ansi(7),
        [SyntaxToken.Comment] = SyntaxColor.Ansi(2),
        [SyntaxToken.Default] = SyntaxColor.Ansi(7),
        [SyntaxToken.Error] = SyntaxColor.Ansi(9),
        [SyntaxToken.ContinuationPrompt] = SyntaxColor.Ansi(7),
        [SyntaxToken.Emphasis] = SyntaxColor.Ansi(14),
        [SyntaxToken.Selection] = SyntaxColor.Ansi(7),
    });

    protected static ChromeStyle DarkChrome(ColorPalette p, string window, string inactive, string hover, string accent) => new(
        IsDark: true,
        WindowBackground: C(window),
        TabActive: p.Background,
        TabInactive: C(inactive),
        TabHover: C(hover),
        Text: C("#FFFFFF"),
        TextDim: C("#A8A8A8"),
        Accent: C(accent),
        Border: C("#3C3C3C"));
}

/// <summary>Класична схема Windows-консолі.</summary>
public sealed class CampbellThemeFactory : ThemeFactoryBase
{
    public override string Id => "Campbell";
    public override string DisplayName => "Campbell (класична консоль)";

    public override ColorPalette CreatePalette() => Palette("#CCCCCC", "#0C0C0C", "#FFFFFF", "#FFFFFF",
        "#0C0C0C", "#C50F1F", "#13A10E", "#C19C00", "#0037DA", "#881798", "#3A96DD", "#CCCCCC",
        "#767676", "#E74856", "#16C60C", "#F9F1A5", "#3B78FF", "#B4009E", "#61D6D6", "#F2F2F2");

    public override SyntaxColorScheme CreateSyntaxScheme() => PsReadLineDefaults();

    public override ChromeStyle CreateChromeStyle() => DarkChrome(CreatePalette(), "#1F1F1F", "#1F1F1F", "#2D2D2D", "#0078D4");
}

/// <summary>Синій фон класичного вікна PowerShell.</summary>
public sealed class PowerShellClassicThemeFactory : ThemeFactoryBase
{
    public override string Id => "PowerShellClassic";
    public override string DisplayName => "PowerShell (синій фон)";

    public override ColorPalette CreatePalette() => Palette("#EEEDF0", "#012456", "#FEFEFE", "#FFFFFF",
        "#0C0C0C", "#C50F1F", "#13A10E", "#C19C00", "#0037DA", "#881798", "#3A96DD", "#CCCCCC",
        "#767676", "#E74856", "#16C60C", "#F9F1A5", "#3B78FF", "#B4009E", "#61D6D6", "#F2F2F2");

    public override SyntaxColorScheme CreateSyntaxScheme()
    {
        // Сірий (8) погано читається на синьому — параметри і оператори робимо світлішими.
        var s = PsReadLineDefaults().Colors.ToDictionary();
        s[SyntaxToken.Parameter] = SyntaxColor.Ansi(14);
        s[SyntaxToken.Operator] = SyntaxColor.Ansi(7);
        s[SyntaxToken.Default] = SyntaxColor.Ansi(15);
        return new SyntaxColorScheme(s);
    }

    public override ChromeStyle CreateChromeStyle() => DarkChrome(CreatePalette(), "#011A3D", "#011A3D", "#0A2C5E", "#3B78FF");
}

public sealed class OneHalfDarkThemeFactory : ThemeFactoryBase
{
    public override string Id => "OneHalfDark";
    public override string DisplayName => "One Half Dark";

    public override ColorPalette CreatePalette() => Palette("#DCDFE4", "#282C34", "#FFFFFF", "#FFFFFF",
        "#282C34", "#E06C75", "#98C379", "#E5C07B", "#61AFEF", "#C678DD", "#56B6C2", "#DCDFE4",
        "#5A6374", "#E06C75", "#98C379", "#E5C07B", "#61AFEF", "#C678DD", "#56B6C2", "#DCDFE4");

    public override SyntaxColorScheme CreateSyntaxScheme()
    {
        var s = PsReadLineDefaults().Colors.ToDictionary();
        s[SyntaxToken.Command] = SyntaxColor.Ansi(4);
        s[SyntaxToken.Keyword] = SyntaxColor.Ansi(5);
        s[SyntaxToken.Variable] = SyntaxColor.Ansi(1);
        s[SyntaxToken.String] = SyntaxColor.Ansi(2);
        s[SyntaxToken.Number] = SyntaxColor.Ansi(3);
        s[SyntaxToken.Type] = SyntaxColor.Ansi(6);
        s[SyntaxToken.Comment] = SyntaxColor.Ansi(8);
        return new SyntaxColorScheme(s);
    }

    public override ChromeStyle CreateChromeStyle() => DarkChrome(CreatePalette(), "#21252B", "#21252B", "#2C313A", "#61AFEF");
}

public sealed class SolarizedDarkThemeFactory : ThemeFactoryBase
{
    public override string Id => "SolarizedDark";
    public override string DisplayName => "Solarized Dark";

    public override ColorPalette CreatePalette() => Palette("#839496", "#002B36", "#FFFFFF", "#FFFFFF",
        "#002B36", "#DC322F", "#859900", "#B58900", "#268BD2", "#D33682", "#2AA198", "#EEE8D5",
        "#073642", "#CB4B16", "#586E75", "#657B83", "#839496", "#6C71C4", "#93A1A1", "#FDF6E3");

    public override SyntaxColorScheme CreateSyntaxScheme() => new(new Dictionary<SyntaxToken, SyntaxColor>
    {
        // У Solarized «яскраві» індекси — це відтінки сірого, тому схема своя.
        [SyntaxToken.Command] = SyntaxColor.Ansi(3),
        [SyntaxToken.Parameter] = SyntaxColor.Ansi(14),
        [SyntaxToken.String] = SyntaxColor.Ansi(6),
        [SyntaxToken.Variable] = SyntaxColor.Ansi(4),
        [SyntaxToken.Number] = SyntaxColor.Ansi(5),
        [SyntaxToken.Operator] = SyntaxColor.Ansi(12),
        [SyntaxToken.Keyword] = SyntaxColor.Ansi(2),
        [SyntaxToken.Type] = SyntaxColor.Ansi(13),
        [SyntaxToken.Member] = SyntaxColor.Ansi(14),
        [SyntaxToken.Comment] = SyntaxColor.Ansi(10),
        [SyntaxToken.Default] = SyntaxColor.Ansi(12),
        [SyntaxToken.Error] = SyntaxColor.Ansi(1),
        [SyntaxToken.ContinuationPrompt] = SyntaxColor.Ansi(12),
        [SyntaxToken.Emphasis] = SyntaxColor.Ansi(9),
        [SyntaxToken.Selection] = SyntaxColor.Ansi(7),
    });

    public override ChromeStyle CreateChromeStyle() => DarkChrome(CreatePalette(), "#00212B", "#00212B", "#073642", "#268BD2");
}

public sealed class SolarizedLightThemeFactory : ThemeFactoryBase
{
    public override string Id => "SolarizedLight";
    public override string DisplayName => "Solarized Light (світла)";

    public override ColorPalette CreatePalette() => Palette("#657B83", "#FDF6E3", "#002B36", "#073642",
        "#002B36", "#DC322F", "#859900", "#B58900", "#268BD2", "#D33682", "#2AA198", "#EEE8D5",
        "#073642", "#CB4B16", "#586E75", "#657B83", "#839496", "#6C71C4", "#93A1A1", "#FDF6E3");

    public override SyntaxColorScheme CreateSyntaxScheme() => new(new Dictionary<SyntaxToken, SyntaxColor>
    {
        // Світла тема: жодних білих/світло-сірих кольорів для тексту.
        [SyntaxToken.Command] = SyntaxColor.Ansi(4),
        [SyntaxToken.Parameter] = SyntaxColor.Ansi(11),
        [SyntaxToken.String] = SyntaxColor.Ansi(6),
        [SyntaxToken.Variable] = SyntaxColor.Ansi(13),
        [SyntaxToken.Number] = SyntaxColor.Ansi(5),
        [SyntaxToken.Operator] = SyntaxColor.Ansi(10),
        [SyntaxToken.Keyword] = SyntaxColor.Ansi(2),
        [SyntaxToken.Type] = SyntaxColor.Ansi(9),
        [SyntaxToken.Member] = SyntaxColor.Ansi(10),
        [SyntaxToken.Comment] = SyntaxColor.Ansi(14),
        [SyntaxToken.Default] = SyntaxColor.Ansi(10),
        [SyntaxToken.Error] = SyntaxColor.Ansi(1),
        [SyntaxToken.ContinuationPrompt] = SyntaxColor.Ansi(11),
        [SyntaxToken.Emphasis] = SyntaxColor.Ansi(3),
        [SyntaxToken.Selection] = SyntaxColor.Ansi(7),
    });

    public override ChromeStyle CreateChromeStyle() => new(
        IsDark: false,
        WindowBackground: C("#EEE8D5"),
        TabActive: C("#FDF6E3"),
        TabInactive: C("#EEE8D5"),
        TabHover: C("#E4DCC4"),
        Text: C("#073642"),
        TextDim: C("#586E75"),
        Accent: C("#268BD2"),
        Border: C("#D3CBB7"));
}

/// <summary>Власна тема проєкту в синьо-жовтих тонах.</summary>
public sealed class KyivNightThemeFactory : ThemeFactoryBase
{
    public override string Id => "KyivNight";
    public override string DisplayName => "Київська ніч (синьо-жовта)";

    public override ColorPalette CreatePalette() => Palette("#E8EEF7", "#0B1A33", "#FFD500", "#3D8BFD",
        "#0B1A33", "#E5484D", "#46A758", "#FFD500", "#3D8BFD", "#9D7BEA", "#4CC3D9", "#C9D4E5",
        "#5C6B85", "#FF6B6B", "#7BD88F", "#FFE45C", "#6FA8FF", "#C3A6FF", "#7FDBEB", "#FFFFFF");

    public override SyntaxColorScheme CreateSyntaxScheme() => new(new Dictionary<SyntaxToken, SyntaxColor>
    {
        [SyntaxToken.Command] = SyntaxColor.Ansi(11),
        [SyntaxToken.Parameter] = SyntaxColor.Ansi(14),
        [SyntaxToken.String] = SyntaxColor.Ansi(10),
        [SyntaxToken.Variable] = SyntaxColor.Ansi(12),
        [SyntaxToken.Number] = SyntaxColor.Ansi(13),
        [SyntaxToken.Operator] = SyntaxColor.Ansi(7),
        [SyntaxToken.Keyword] = SyntaxColor.Ansi(3),
        [SyntaxToken.Type] = SyntaxColor.Ansi(6),
        [SyntaxToken.Member] = SyntaxColor.Ansi(7),
        [SyntaxToken.Comment] = SyntaxColor.Ansi(8),
        [SyntaxToken.Default] = SyntaxColor.Ansi(15),
        [SyntaxToken.Error] = SyntaxColor.Ansi(9),
        [SyntaxToken.ContinuationPrompt] = SyntaxColor.Ansi(8),
        [SyntaxToken.Emphasis] = SyntaxColor.Ansi(11),
        [SyntaxToken.Selection] = SyntaxColor.Ansi(4),
    });

    public override ChromeStyle CreateChromeStyle() => DarkChrome(CreatePalette(), "#081427", "#081427", "#13274A", "#FFD500");
}

/// <summary>Реєстр доступних фабрик тем.</summary>
public static class ThemeRegistry
{
    public static IReadOnlyList<ITerminalThemeFactory> All { get; } =
    [
        new CampbellThemeFactory(),
        new PowerShellClassicThemeFactory(),
        new OneHalfDarkThemeFactory(),
        new SolarizedDarkThemeFactory(),
        new SolarizedLightThemeFactory(),
        new KyivNightThemeFactory(),
    ];

    public static ITerminalThemeFactory Get(string? id) =>
        All.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
