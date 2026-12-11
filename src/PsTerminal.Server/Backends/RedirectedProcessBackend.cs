using System.Diagnostics;
using System.Text;

namespace PsTerminal.Server.Backends;

/// <summary>
/// ПАТЕРН BRIDGE — альтернативна реалізація: звичайний процес з перенаправленими
/// stdin/stdout/stderr (для систем без ConPTY або для демонстрації, ключ сервера --backend pipes).
/// Оскільки справжньої консолі немає, бекенд сам реалізує просту «дисципліну рядка»:
/// відлуння символів, Backspace і передачу рядка процесу по Enter.
/// </summary>
public sealed class RedirectedProcessBackend : IConsoleBackend
{
    private readonly object _sync = new();
    private readonly StringBuilder _line = new();
    private Process? _process;
    private Func<ReadOnlyMemory<byte>, Task>? _sink;
    private readonly SemaphoreSlim _sinkGate = new(1, 1);

    public string Name => "Redirected pipes";
    public int ProcessId => _process?.Id ?? 0;

    public void Start(ProcessStartSpec spec, int columns, int rows)
    {
        var (file, args) = SplitCommandLine(spec.CommandLine);
        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (!string.IsNullOrWhiteSpace(spec.WorkingDirectory) && Directory.Exists(spec.WorkingDirectory))
            psi.WorkingDirectory = spec.WorkingDirectory;
        foreach (var (k, v) in spec.Environment)
            psi.Environment[k] = v;
        _process = Process.Start(psi) ?? throw new InvalidOperationException("Не вдалося запустити процес");
    }

    public void WriteInput(ReadOnlySpan<byte> data)
    {
        var text = Encoding.UTF8.GetString(data);
        var echo = new StringBuilder();
        string? completed = null;
        lock (_sync)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\x1b')
                {
                    // Пропускаємо VT-послідовності клавіш (стрілки тощо) — редагування рядка не підтримується.
                    i++;
                    while (i < text.Length && !(text[i] >= '@' && text[i] <= '~' && text[i] != '[' && text[i] != 'O')) i++;
                    continue;
                }
                switch (c)
                {
                    case '\r':
                    case '\n':
                        completed = (completed ?? "") + _line + "\r\n";
                        _line.Clear();
                        echo.Append("\r\n");
                        break;
                    case '\x7f':
                    case '\b':
                        if (_line.Length > 0)
                        {
                            _line.Length--;
                            echo.Append("\b \b");
                        }
                        break;
                    case '\x03':
                        echo.Append("^C\r\n");
                        _line.Clear();
                        break;
                    default:
                        if (c >= ' ')
                        {
                            _line.Append(c);
                            echo.Append(c);
                        }
                        break;
                }
            }
        }
        if (echo.Length > 0) Emit(echo.ToString());
        if (completed != null && _process is { HasExited: false } p)
        {
            p.StandardInput.Write(completed);
            p.StandardInput.Flush();
        }
    }

    public void Resize(int columns, int rows)
    {
        // Перенаправлені канали не мають розміру вікна.
    }

    public async Task PumpOutputAsync(Func<ReadOnlyMemory<byte>, Task> onData, CancellationToken ct)
    {
        var p = _process ?? throw new InvalidOperationException("Процес не запущено");
        _sink = onData;
        await Task.WhenAll(PumpAsync(p.StandardOutput, ct), PumpAsync(p.StandardError, ct)).ConfigureAwait(false);
    }

    private async Task PumpAsync(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[4096];
        while (!ct.IsCancellationRequested)
        {
            int n;
            try { n = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false); }
            catch { break; }
            if (n <= 0) break;
            // У каналах рядки закінчуються \n — терміналу потрібен \r\n.
            var text = new string(buffer, 0, n).Replace("\r\n", "\n").Replace("\n", "\r\n");
            await EmitAsync(text).ConfigureAwait(false);
        }
    }

    private void Emit(string text) => _ = EmitAsync(text);

    private async Task EmitAsync(string text)
    {
        var sink = _sink;
        if (sink is null) return;
        await _sinkGate.WaitAsync().ConfigureAwait(false);
        try { await sink(Encoding.UTF8.GetBytes(text)).ConfigureAwait(false); }
        finally { _sinkGate.Release(); }
    }

    public async Task<int> WaitForExitAsync()
    {
        var p = _process;
        if (p is null) return -1;
        await p.WaitForExitAsync().ConfigureAwait(false);
        return p.ExitCode;
    }

    public void CloseConsole()
    {
        try { _process?.StandardInput.Close(); } catch { }
    }

    public void Terminate()
    {
        try
        {
            if (_process is { HasExited: false } p) p.Kill(entireProcessTree: true);
        }
        catch { }
    }

    public void Dispose()
    {
        Terminate();
        _process?.Dispose();
    }

    internal static (string File, string Args) SplitCommandLine(string commandLine)
    {
        commandLine = commandLine.TrimStart();
        if (commandLine.StartsWith('"'))
        {
            int end = commandLine.IndexOf('"', 1);
            if (end > 0)
                return (commandLine[1..end], commandLine[(end + 1)..].TrimStart());
        }
        int space = commandLine.IndexOf(' ');
        return space < 0 ? (commandLine, "") : (commandLine[..space], commandLine[(space + 1)..].TrimStart());
    }
}
