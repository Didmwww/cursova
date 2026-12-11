using System.IO;
using PsTerminal.Protocol;

namespace PsTerminal.App.Profiles;

/// <summary>Профіль оболонки, який можна відкрити в новій вкладці.</summary>
public sealed record ShellProfile(string Id, string Name, SessionKind Kind, string Executable, string? Arguments = null);

/// <summary>Що саме запустити в новій панелі.</summary>
public sealed class LaunchSpec
{
    public required string Title { get; init; }
    public SessionKind Kind { get; init; }
    public required string Executable { get; init; }
    public string? Arguments { get; init; }
    public string? StartupCommand { get; init; }
    public string? WorkingDirectory { get; init; }
    public ShellProfile? Profile { get; init; }
    /// <summary>Якщо задано — перекриває налаштування «закривати після завершення».</summary>
    public Settings.CloseOnExitMode? CloseOnExit { get; init; }

    public static LaunchSpec FromProfile(ShellProfile profile, string? workingDirectory) => new()
    {
        Title = profile.Name,
        Kind = profile.Kind,
        Executable = profile.Executable,
        Arguments = profile.Arguments,
        WorkingDirectory = workingDirectory,
        Profile = profile,
    };

    /// <summary>Специфікація для довільного файлу: .exe/.com/.bat/.cmd або скрипт .ps1.</summary>
    public static LaunchSpec ForFile(string path, string? arguments, string? workingDirectory, ShellProfile powerShell)
    {
        var name = Path.GetFileName(path);
        if (Path.GetExtension(path).Equals(".ps1", StringComparison.OrdinalIgnoreCase))
        {
            var escaped = path.Replace("'", "''");
            return new LaunchSpec
            {
                Title = name,
                Kind = SessionKind.PowerShell,
                Executable = powerShell.Executable,
                StartupCommand = $"& '{escaped}' {arguments}".TrimEnd(),
                WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(path),
                Profile = powerShell,
            };
        }
        return new LaunchSpec
        {
            Title = name,
            Kind = SessionKind.Executable,
            Executable = path,
            Arguments = arguments,
            WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(path),
            CloseOnExit = Settings.CloseOnExitMode.Never,
        };
    }
}

public static class ProfileCatalog
{
    private static IReadOnlyList<ShellProfile>? _profiles;

    public static IReadOnlyList<ShellProfile> All => _profiles ??= Detect();

    public static ShellProfile WindowsPowerShell => All.First(p => p.Id == "powershell");

    public static ShellProfile GetDefault(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? All.FirstOrDefault(p => p.Id == "pwsh")
        ?? WindowsPowerShell;

    private static IReadOnlyList<ShellProfile> Detect()
    {
        var list = new List<ShellProfile>();
        var pwsh = FindPwsh();
        if (pwsh != null)
            list.Add(new ShellProfile("pwsh", "PowerShell 7", SessionKind.PowerShell, pwsh));

        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var winPs = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
        list.Add(new ShellProfile("powershell", "Windows PowerShell", SessionKind.PowerShell, File.Exists(winPs) ? winPs : "powershell.exe"));
        list.Add(new ShellProfile("cmd", "Командний рядок", SessionKind.Executable, Path.Combine(system, "cmd.exe")));
        return list;
    }

    private static string? FindPwsh()
    {
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7-preview", "pwsh.exe"),
        };
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try { candidates.Add(Path.Combine(dir.Trim(), "pwsh.exe")); } catch { }
        }
        return candidates.FirstOrDefault(File.Exists);
    }
}
