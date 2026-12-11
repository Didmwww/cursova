using PsTerminal.Protocol;
using PsTerminal.Server.Backends;

namespace PsTerminal.Server.Sessions;

/// <summary>
/// ПАТЕРН BRIDGE — «Абстракція».
/// Сесія терміналу знає, ЩО запускати (оболонку PowerShell чи довільну програму) і з якими параметрами,
/// але делегує, ЯК саме розмістити процес, об'єкту-реалізації <see cref="IConsoleBackend"/>.
/// Ієрархії абстракцій (PowerShellSession, ExecutableSession) і реалізацій
/// (ConPtyBackend, RedirectedProcessBackend) розвиваються незалежно одна від одної.
/// </summary>
public abstract class TerminalSession : IDisposable
{
    protected TerminalSession(int id, IConsoleBackend backend, SessionRequest request)
    {
        Id = id;
        Backend = backend;
        Request = request;
    }

    public int Id { get; }
    protected IConsoleBackend Backend { get; }
    protected SessionRequest Request { get; }
    public string CommandLine { get; private set; } = "";
    public string BackendName => Backend.Name;
    public int ProcessId => Backend.ProcessId;

    /// <summary>Шаблонний метод запуску: конкретні сесії визначають лише командний рядок і середовище.</summary>
    public void Start()
    {
        CommandLine = BuildCommandLine();
        var spec = new ProcessStartSpec(CommandLine, ResolveWorkingDirectory(), BuildEnvironment());
        Backend.Start(spec, Request.Columns, Request.Rows);
    }

    protected abstract string BuildCommandLine();

    protected virtual Dictionary<string, string> BuildEnvironment()
    {
        var env = new Dictionary<string, string>(Request.Environment, StringComparer.OrdinalIgnoreCase)
        {
            ["TERM_PROGRAM"] = "PsTerminal",
            ["COLORTERM"] = "truecolor",
        };
        return env;
    }

    protected virtual string? ResolveWorkingDirectory()
    {
        var dir = Request.WorkingDirectory;
        if (!string.IsNullOrWhiteSpace(dir))
        {
            dir = Environment.ExpandEnvironmentVariables(dir);
            if (Directory.Exists(dir)) return dir;
        }
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public void Write(ReadOnlySpan<byte> data) => Backend.WriteInput(data);
    public void Resize(int columns, int rows) => Backend.Resize(columns, rows);
    public Task PumpOutputAsync(Func<ReadOnlyMemory<byte>, Task> onData, CancellationToken ct) => Backend.PumpOutputAsync(onData, ct);
    public Task<int> WaitForExitAsync() => Backend.WaitForExitAsync();
    public void CloseConsole() => Backend.CloseConsole();
    public void Terminate() => Backend.Terminate();

    public void Dispose()
    {
        Backend.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Екранування аргументу командного рядка за правилами CommandLineToArgvW.</summary>
    public static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0) return arg;
        var sb = new System.Text.StringBuilder("\"");
        int backslashes = 0;
        foreach (char c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1).Append('"');
            }
            else
            {
                sb.Append('\\', backslashes).Append(c);
            }
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }
}
