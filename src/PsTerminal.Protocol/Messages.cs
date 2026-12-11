namespace PsTerminal.Protocol;

/// <summary>Що саме запускати в сесії.</summary>
public enum SessionKind
{
    /// <summary>Оболонка PowerShell (powershell.exe / pwsh.exe) з ініціалізацією підсвітки синтаксису.</summary>
    PowerShell,
    /// <summary>Довільний виконуваний файл.</summary>
    Executable,
}

/// <summary>Запит клієнта на створення сесії.</summary>
public sealed class SessionRequest
{
    public SessionKind Kind { get; set; } = SessionKind.PowerShell;

    /// <summary>Шлях або ім'я виконуваного файлу (powershell.exe, pwsh.exe, C:\app.exe ...).</summary>
    public string Executable { get; set; } = "powershell.exe";

    /// <summary>Аргументи командного рядка (для Executable).</summary>
    public string? Arguments { get; set; }

    /// <summary>Команда PowerShell, яку треба виконати одразу після запуску (для PowerShell).</summary>
    public string? StartupCommand { get; set; }

    public string? WorkingDirectory { get; set; }
    public int Columns { get; set; } = 120;
    public int Rows { get; set; } = 30;

    /// <summary>Додаткові змінні середовища.</summary>
    public Dictionary<string, string> Environment { get; set; } = new();
}

/// <summary>Відповідь сервера: сесію створено.</summary>
public sealed class SessionInfo
{
    public int SessionId { get; set; }
    public int ProcessId { get; set; }
    public string Backend { get; set; } = "";
    public string CommandLine { get; set; } = "";
}

/// <summary>Параметри підключення до сервера.</summary>
public static class ServerEndpoint
{
    public static string PipeName => "PsTerminal.Server.v1." + Sanitize(System.Environment.UserName);
    public static string MutexName => @"Local\PsTerminal.Server.v1." + Sanitize(System.Environment.UserName);
    public const string ServerExecutableName = "PsTerminal.Server.exe";

    private static string Sanitize(string s)
    {
        var chars = s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        return new string(chars);
    }
}
