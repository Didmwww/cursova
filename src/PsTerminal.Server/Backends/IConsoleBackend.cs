namespace PsTerminal.Server.Backends;

/// <summary>Що і як запускати: командний рядок, тека, змінні середовища.</summary>
public sealed record ProcessStartSpec(string CommandLine, string? WorkingDirectory, IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// ПАТЕРН BRIDGE — «Реалізація» (Implementor).
/// Низькорівневий спосіб розміщення консольного процесу: справжня псевдоконсоль Windows (ConPTY)
/// або звичайні перенаправлені канали. Абстракція <see cref="Sessions.TerminalSession"/>
/// працює лише через цей інтерфейс і не знає, яка реалізація під нею.
/// </summary>
public interface IConsoleBackend : IDisposable
{
    string Name { get; }
    int ProcessId { get; }

    void Start(ProcessStartSpec spec, int columns, int rows);

    /// <summary>Записати введення (UTF-8 / VT-послідовності клавіш).</summary>
    void WriteInput(ReadOnlySpan<byte> data);

    void Resize(int columns, int rows);

    /// <summary>Читає вивід процесу, поки він не закінчиться, і передає його в <paramref name="onData"/>.</summary>
    Task PumpOutputAsync(Func<ReadOnlyMemory<byte>, Task> onData, CancellationToken ct);

    Task<int> WaitForExitAsync();

    /// <summary>Закрити консоль після завершення процесу, щоб потік виводу дійшов до кінця.</summary>
    void CloseConsole();

    /// <summary>Примусово завершити процес і всіх, хто підключений до консолі.</summary>
    void Terminate();
}
