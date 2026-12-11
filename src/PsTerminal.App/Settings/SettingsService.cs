using System.IO;
using System.Text;
using System.Text.Json;
using PsTerminal.Core.Theming;

namespace PsTerminal.App.Settings;

/// <summary>Повний набір продуктів теми з урахуванням налаштувань користувача.</summary>
public sealed record ThemeBundle(ITerminalThemeFactory Factory, ColorPalette Palette, SyntaxColorScheme Syntax, ChromeStyle Chrome);

/// <summary>Завантаження, збереження і розсилка змін налаштувань.</summary>
public sealed class SettingsService
{
    public SettingsService()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        // PSTERMINAL_CONFIG_DIR дозволяє тримати окремий набір налаштувань (портативний режим, тести).
        var custom = Environment.GetEnvironmentVariable("PSTERMINAL_CONFIG_DIR");
        SettingsPath = Path.Combine(string.IsNullOrWhiteSpace(custom) ? Path.Combine(roaming, "PsTerminal") : custom, "settings.json");
        SyntaxFilePath = Path.Combine(string.IsNullOrWhiteSpace(custom) ? Path.Combine(local, "PsTerminal") : custom, "syntax-colors.json");
        Current = new TerminalSettings();
        Theme = BuildTheme(Current);
    }

    public string SettingsPath { get; }
    /// <summary>Файл з escape-послідовностями кольорів, який читають сесії PowerShell.</summary>
    public string SyntaxFilePath { get; }
    public TerminalSettings Current { get; private set; }
    public ThemeBundle Theme { get; private set; }

    public event EventHandler? Changed;

    public void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                Current = JsonSerializer.Deserialize<TerminalSettings>(json, TerminalSettings.JsonOptions) ?? new TerminalSettings();
            }
        }
        catch
        {
            Current = new TerminalSettings();
        }
        Current.Normalize();
        Theme = BuildTheme(Current);
        WriteSyntaxFile();
    }

    public void Update(TerminalSettings settings)
    {
        settings.Normalize();
        Current = settings;
        Theme = BuildTheme(settings);
        Save();
        WriteSyntaxFile();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            WriteAtomic(SettingsPath, JsonSerializer.Serialize(Current, TerminalSettings.JsonOptions));
        }
        catch
        {
            // Налаштування не критичні — термінал має працювати навіть без запису на диск.
        }
    }

    public static ThemeBundle BuildTheme(TerminalSettings s)
    {
        var factory = ThemeRegistry.Get(s.Theme);
        var palette = factory.CreatePalette();
        RgbColor? bg = RgbColor.TryParse(s.Background.Color, out var b) ? b : null;
        RgbColor? fg = RgbColor.TryParse(s.ForegroundColor, out var f) ? f : null;
        RgbColor? cursor = RgbColor.TryParse(s.CursorColor, out var c) ? c : null;
        palette = palette.With(foreground: fg, background: bg, cursor: cursor);
        var syntax = factory.CreateSyntaxScheme().WithOverrides(s.SyntaxColors);
        var chrome = factory.CreateChromeStyle();
        if (bg is { } custom) chrome = chrome with { TabActive = custom };
        return new ThemeBundle(factory, palette, syntax, chrome);
    }

    private void WriteSyntaxFile()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SyntaxFilePath)!);
            WriteAtomic(SyntaxFilePath, Theme.Syntax.ToPsReadLineJson(Theme.Palette));
        }
        catch
        {
        }
    }

    /// <summary>Запис через тимчасовий файл, щоб PowerShell ніколи не прочитав напівзаписаний JSON.</summary>
    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
