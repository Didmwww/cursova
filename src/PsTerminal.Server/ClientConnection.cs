using System.IO.Pipes;
using PsTerminal.Protocol;
using PsTerminal.Server.Commands;
using PsTerminal.Server.Sessions;

namespace PsTerminal.Server;

/// <summary>
/// Обслуговує одного клієнта (одну панель терміналу): створює сесію, пересилає вивід процесу
/// клієнту, а кадри клієнта виконує як команди.
/// </summary>
public sealed class ClientConnection
{
    private readonly Stream _stream;
    private readonly SessionFactory _factory;
    private readonly ServerLog _log;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public ClientConnection(Stream stream, SessionFactory factory, ServerLog log)
    {
        _stream = stream;
        _factory = factory;
        _log = log;
    }

    public async Task RunAsync(CancellationToken serverToken)
    {
        var first = await FrameCodec.ReadAsync(_stream, serverToken).ConfigureAwait(false);
        if (first is null) return;
        if (first.Type != MessageType.CreateSession)
        {
            await SendAsync(Frame.Text(MessageType.Error, "Очікувався запит CreateSession")).ConfigureAwait(false);
            return;
        }

        var request = first.ReadJson<SessionRequest>();
        TerminalSession session;
        try
        {
            session = _factory.Create(request);
            session.Start();
        }
        catch (Exception ex)
        {
            _log.Error($"Не вдалося створити сесію ({request.Executable}): {ex.Message}");
            await SendAsync(Frame.Text(MessageType.Error, ex.Message)).ConfigureAwait(false);
            return;
        }

        _log.Info($"Сесія #{session.Id}: {session.BackendName}, PID {session.ProcessId}, {request.Kind} {request.Executable}");
        using (session)
        {
            await SendAsync(Frame.Json(MessageType.SessionCreated, new SessionInfo
            {
                SessionId = session.Id,
                ProcessId = session.ProcessId,
                Backend = session.BackendName,
                CommandLine = session.CommandLine,
            })).ConfigureAwait(false);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
            long lastOutputTicks = Environment.TickCount64;
            var pump = session.PumpOutputAsync(async data =>
            {
                Interlocked.Exchange(ref lastOutputTicks, Environment.TickCount64);
                await SendAsync(new Frame(MessageType.Output, data.ToArray())).ConfigureAwait(false);
            }, cts.Token);

            var exitTask = session.WaitForExitAsync();
            var readTask = ReadCommandsAsync(session, cts.Token);
            var finished = await Task.WhenAny(exitTask, readTask).ConfigureAwait(false);

            if (finished == exitTask)
            {
                int code = await exitTask.ConfigureAwait(false);
                // Даємо консолі дописати останній кадр виводу, потім закриваємо її — потік виводу отримає EOF.
                var deadline = Environment.TickCount64 + 1000;
                while (Environment.TickCount64 < deadline &&
                       Environment.TickCount64 - Interlocked.Read(ref lastOutputTicks) < 150)
                    await Task.Delay(30).ConfigureAwait(false);
                session.CloseConsole();
                await Task.WhenAny(pump, Task.Delay(2000)).ConfigureAwait(false);
                _log.Info($"Сесія #{session.Id}: процес завершився з кодом {code}");
                try { await SendAsync(Frame.Int32(MessageType.Exited, code)).ConfigureAwait(false); } catch { }
            }
            else
            {
                _log.Info($"Сесія #{session.Id}: клієнт від'єднався, завершуємо процес");
                session.Terminate();
            }
            cts.Cancel();
            await Task.WhenAny(pump, Task.Delay(1000)).ConfigureAwait(false);
        }
    }

    private async Task ReadCommandsAsync(TerminalSession session, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var frame = await FrameCodec.ReadAsync(_stream, ct).ConfigureAwait(false);
                if (frame is null) return; // клієнт закрив з'єднання
                var command = SessionCommandFactory.FromFrame(frame);
                if (command is null) continue;
                command.Execute(session);
                if (command.EndsSession) return;
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    private async Task SendAsync(Frame frame)
    {
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_stream is PipeStream { IsConnected: false }) return;
            await FrameCodec.WriteAsync(_stream, frame).ConfigureAwait(false);
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            _writeLock.Release();
        }
    }
}
