using PsTerminal.Protocol;
using PsTerminal.Server.Sessions;

namespace PsTerminal.Server.Commands;

/// <summary>
/// ПАТЕРН COMMAND (серверна сторона): кожен кадр від клієнта перетворюється на об'єкт-команду,
/// який виконується над сесією. Обробник з'єднання не знає подробиць окремих команд.
/// </summary>
public interface ISessionCommand
{
    /// <summary>true, якщо після виконання сесію треба завершити.</summary>
    bool EndsSession { get; }
    void Execute(TerminalSession session);
}

public sealed class InputCommand(byte[] data) : ISessionCommand
{
    public bool EndsSession => false;
    public void Execute(TerminalSession session) => session.Write(data);
}

public sealed class ResizeCommand(int columns, int rows) : ISessionCommand
{
    public bool EndsSession => false;
    public void Execute(TerminalSession session) => session.Resize(Math.Max(columns, 2), Math.Max(rows, 1));
}

public sealed class CloseSessionCommand : ISessionCommand
{
    public bool EndsSession => true;
    public void Execute(TerminalSession session) => session.Terminate();
}

public static class SessionCommandFactory
{
    public static ISessionCommand? FromFrame(Frame frame) => frame.Type switch
    {
        MessageType.Input => new InputCommand(frame.Payload),
        MessageType.Resize => frame.ReadResize() is var (c, r) ? new ResizeCommand(c, r) : null,
        MessageType.Close => new CloseSessionCommand(),
        _ => null,
    };
}
