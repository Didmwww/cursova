using System.Text.Json;
using System.Text.Json.Serialization;

namespace PsTerminal.App.Settings;

public enum BackgroundKind
{
    Solid,
    Gradient,
    Image,
}

public enum CloseOnExitMode
{
    /// <summary>Закривати панель, якщо процес завершився успішно (код 0).</summary>
    Graceful,
    Always,
    Never,
}

public enum CursorStyleKind
{
    Bar,
    Block,
    Underline,
    HollowBox,
}

public sealed class BackgroundSettings
{
    public BackgroundKind Kind { get; set; } = BackgroundKind.Solid;
    /// <summary>null — колір фону з теми.</summary>
    public string? Color { get; set; }
    public string GradientColor { get; set; } = "#1B2A4A";
    public double GradientAngle { get; set; } = 90;
    public string? ImagePath { get; set; }
    public double ImageOpacity { get; set; } = 0.35;
    public string ImageStretch { get; set; } = "UniformToFill";
}

/// <summary>Налаштування терміналу (зберігаються у %APPDATA%\PsTerminal\settings.json).</summary>
public sealed class TerminalSettings
{
    public string Theme { get; set; } = "Campbell";
    public string FontFamily { get; set; } = "Cascadia Mono";
    public double FontSize { get; set; } = 12;
    public string? ForegroundColor { get; set; }
    public string? CursorColor { get; set; }
    public CursorStyleKind CursorStyle { get; set; } = CursorStyleKind.Bar;
    public bool CursorBlink { get; set; } = true;
    public double Padding { get; set; } = 8;
    public BackgroundSettings Background { get; set; } = new();
    /// <summary>Перевизначені кольори синтаксису: ім'я конструкції → "#RRGGBB".</summary>
    public Dictionary<string, string> SyntaxColors { get; set; } = new();

    public int InitialColumns { get; set; } = 120;
    public int InitialRows { get; set; } = 30;
    public bool StartMaximized { get; set; }

    public string DefaultProfile { get; set; } = "";
    public string? StartingDirectory { get; set; }
    public int ScrollbackLines { get; set; } = 9000;
    public CloseOnExitMode CloseOnExit { get; set; } = CloseOnExitMode.Graceful;
    public bool CopyOnSelect { get; set; }
    public bool ConfirmCloseMultipleTabs { get; set; } = true;
    public bool BellSound { get; set; } = true;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public TerminalSettings Clone() =>
        JsonSerializer.Deserialize<TerminalSettings>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions)!;

    public void Normalize()
    {
        FontSize = Math.Clamp(FontSize, 6, 48);
        Padding = Math.Clamp(Padding, 0, 40);
        InitialColumns = Math.Clamp(InitialColumns, 20, 500);
        InitialRows = Math.Clamp(InitialRows, 5, 200);
        ScrollbackLines = Math.Clamp(ScrollbackLines, 0, 100_000);
        Background ??= new BackgroundSettings();
        Background.ImageOpacity = Math.Clamp(Background.ImageOpacity, 0, 1);
        SyntaxColors ??= new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(FontFamily)) FontFamily = "Cascadia Mono";
    }
}
