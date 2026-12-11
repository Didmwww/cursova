using PsTerminal.Protocol;
using PsTerminal.Server.Backends;

namespace PsTerminal.Server.Sessions;

/// <summary>
/// ПАТЕРН BRIDGE — уточнена абстракція: довільний виконуваний файл (.exe, .bat, .cmd, .com).
/// </summary>
public sealed class ExecutableSession : TerminalSession
{
    public ExecutableSession(int id, IConsoleBackend backend, SessionRequest request)
        : base(id, backend, request)
    {
    }

    protected override string BuildCommandLine()
    {
        var exe = Environment.ExpandEnvironmentVariables(Request.Executable);
        var ext = Path.GetExtension(exe).ToLowerInvariant();
        var args = Request.Arguments ?? "";
        if (ext is ".bat" or ".cmd")
        {
            // Пакетні файли виконує cmd.exe; зовнішні лапки потрібні за правилами cmd /c.
            return $"cmd.exe /c \"{Quote(exe)} {args}\"".TrimEnd();
        }
        return string.IsNullOrWhiteSpace(args) ? Quote(exe) : $"{Quote(exe)} {args}";
    }
}
