using System.IO.Pipes;
using PsTerminal.Server.Sessions;

namespace PsTerminal.Server;

/// <summary>
/// КЛІЄНТ-СЕРВЕР: сервер терміналу. Приймає підключення клієнтів через іменований канал
/// (доступний лише поточному користувачу), для кожного підключення створює окрему сесію.
/// У режимі auto-exit завершується, коли клієнтів немає довше за заданий час.
/// </summary>
public sealed class TerminalServer
{
    private readonly string _pipeName;
    private readonly SessionFactory _factory;
    private readonly ServerLog _log;
    private readonly TimeSpan? _idleTimeout;
    private int _activeClients;
    private long _lastActivity = Environment.TickCount64;

    public TerminalServer(string pipeName, SessionFactory factory, ServerLog log, TimeSpan? idleTimeout)
    {
        _pipeName = pipeName;
        _factory = factory;
        _log = log;
        _idleTimeout = idleTimeout;
    }

    public int ActiveClients => Volatile.Read(ref _activeClients);

    public async Task RunAsync(CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var idleMonitor = _idleTimeout is { } timeout ? MonitorIdleAsync(timeout, cts) : Task.CompletedTask;
        var handlers = new List<Task>();
        _log.Info($"Сервер слухає канал \\\\.\\pipe\\{_pipeName}");

        while (!cts.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 64 * 1024, 64 * 1024);
            try
            {
                await pipe.WaitForConnectionAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                break;
            }

            Interlocked.Increment(ref _activeClients);
            Touch();
            handlers.RemoveAll(t => t.IsCompleted);
            handlers.Add(HandleClientAsync(pipe, cts.Token));
        }

        _log.Info("Сервер зупиняється…");
        await Task.WhenAny(Task.WhenAll(handlers), Task.Delay(3000)).ConfigureAwait(false);
        await idleMonitor.ConfigureAwait(false);
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await Task.Yield();
        try
        {
            var connection = new ClientConnection(pipe, _factory, _log);
            await connection.RunAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error($"Помилка з'єднання: {ex.Message}");
        }
        catch (OperationCanceledException) { }
        finally
        {
            try { await pipe.DisposeAsync().ConfigureAwait(false); } catch { }
            Interlocked.Decrement(ref _activeClients);
            Touch();
        }
    }

    private void Touch() => Interlocked.Exchange(ref _lastActivity, Environment.TickCount64);

    private async Task MonitorIdleAsync(TimeSpan timeout, CancellationTokenSource cts)
    {
        try
        {
            while (!cts.IsCancellationRequested)
            {
                await Task.Delay(1000, cts.Token).ConfigureAwait(false);
                if (ActiveClients == 0 &&
                    Environment.TickCount64 - Interlocked.Read(ref _lastActivity) > timeout.TotalMilliseconds)
                {
                    _log.Info("Немає клієнтів — автоматичне завершення.");
                    cts.Cancel();
                }
            }
        }
        catch (OperationCanceledException) { }
    }
}
