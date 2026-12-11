using PsTerminal.Protocol;
using PsTerminal.Server.Backends;

namespace PsTerminal.Server.Sessions;

/// <summary>Збирає «міст»: обирає абстракцію за типом запиту і реалізацію за можливостями системи.</summary>
public sealed class SessionFactory
{
    private readonly bool _forcePipes;
    private int _nextId;

    public SessionFactory(bool forcePipes = false)
    {
        _forcePipes = forcePipes;
    }

    public TerminalSession Create(SessionRequest request)
    {
        int id = Interlocked.Increment(ref _nextId);
        IConsoleBackend backend = !_forcePipes && ConPtyBackend.IsSupported
            ? new ConPtyBackend()
            : new RedirectedProcessBackend();

        return request.Kind switch
        {
            SessionKind.PowerShell => new PowerShellSession(id, backend, request),
            SessionKind.Executable => new ExecutableSession(id, backend, request),
            _ => throw new NotSupportedException($"Невідомий тип сесії: {request.Kind}"),
        };
    }
}
