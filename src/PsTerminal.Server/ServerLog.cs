namespace PsTerminal.Server;

/// <summary>Простий журнал сервера: консоль + файл %LOCALAPPDATA%\PsTerminal\server.log.</summary>
public sealed class ServerLog
{
    private readonly object _sync = new();
    private readonly string? _file;

    public ServerLog(bool toFile)
    {
        if (!toFile) return;
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PsTerminal");
            Directory.CreateDirectory(dir);
            _file = Path.Combine(dir, "server.log");
            if (File.Exists(_file) && new FileInfo(_file).Length > 1024 * 1024) File.Delete(_file);
            // BOM — щоб і Блокнот, і Windows PowerShell 5.1 (Get-Content) правильно показували кирилицю.
            if (!File.Exists(_file)) File.WriteAllBytes(_file, [0xEF, 0xBB, 0xBF]);
        }
        catch
        {
            _file = null;
        }
    }

    public void Info(string message) => Write("INFO", message);
    public void Error(string message) => Write("ERROR", message);

    private void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}";
        lock (_sync)
        {
            try { Console.WriteLine(line); } catch { }
            if (_file != null)
            {
                try { File.AppendAllText(_file, line + Environment.NewLine); } catch { }
            }
        }
    }
}
