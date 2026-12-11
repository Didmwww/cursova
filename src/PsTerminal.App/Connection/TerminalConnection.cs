using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Channels;
using PsTerminal.Protocol;

namespace PsTerminal.App.Connection;

/// <summary>
/// КЛІЄНТ-СЕРВЕР: клієнтська сторона однієї сесії. Надсилає введення/зміну розміру,
/// отримує вивід і повідомлення про завершення процесу.
/// </summary>
public sealed class TerminalConnection : IDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly Channel<Frame> _outgoing = Channel.CreateUnbounded<Frame>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _cts = new();
    private int _disposed;

    private TerminalConnection(NamedPipeClientStream pipe, SessionInfo info)
    {
        _pipe = pipe;
        Info = info;
    }

    public SessionInfo Info { get; }

    /// <summary>Вивід процесу (викликається у фоновому потоці).</summary>
    public event Action<ReadOnlyMemory<byte>>? OutputReceived;
    public event Action<int>? Exited;
    public event Action<string>? Disconnected;

    public static async Task<TerminalConnection> OpenAsync(SessionRequest request, CancellationToken ct)
    {
        var pipe = await ServerLauncher.ConnectAsync(ct).ConfigureAwait(false);
        try
        {
            await FrameCodec.WriteAsync(pipe, Frame.Json(MessageType.CreateSession, request), ct).ConfigureAwait(false);
            var response = await FrameCodec.ReadAsync(pipe, ct).ConfigureAwait(false)
                           ?? throw new IOException("Сервер закрив з'єднання.");
            if (response.Type == MessageType.Error)
                throw new InvalidOperationException(response.ReadText());
            if (response.Type != MessageType.SessionCreated)
                throw new InvalidDataException($"Неочікувана відповідь сервера: {response.Type}");
            return new TerminalConnection(pipe, response.ReadJson<SessionInfo>());
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Запустити обмін даними (після підписки на події).</summary>
    public void Start()
    {
        _ = Task.Run(ReadLoopAsync);
        _ = Task.Run(WriteLoopAsync);
    }

    public void Send(byte[] data)
    {
        if (data.Length > 0) _outgoing.Writer.TryWrite(new Frame(MessageType.Input, data));
    }

    public void SendText(string text) => Send(Encoding.UTF8.GetBytes(text));

    public void Resize(int columns, int rows) => _outgoing.Writer.TryWrite(Frame.Resize(columns, rows));

    private async Task ReadLoopAsync()
    {
        string reason = "З'єднання з сервером розірвано.";
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var frame = await FrameCodec.ReadAsync(_pipe, _cts.Token).ConfigureAwait(false);
                if (frame is null) break;
                switch (frame.Type)
                {
                    case MessageType.Output:
                        OutputReceived?.Invoke(frame.Payload);
                        break;
                    case MessageType.Exited:
                        Exited?.Invoke(frame.ReadInt32());
                        return;
                    case MessageType.Error:
                        reason = frame.ReadText();
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidDataException)
        {
            reason = ex.Message;
        }
        if (Volatile.Read(ref _disposed) == 0) Disconnected?.Invoke(reason);
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            await foreach (var frame in _outgoing.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                await FrameCodec.WriteAsync(_pipe, frame, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch
        {
            // канал закрито — читальний цикл повідомить про розрив
        }
        finally
        {
            _cts.Cancel();
            try { await _pipe.DisposeAsync().ConfigureAwait(false); } catch { }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        // Повідомляємо сервер, що сесію треба закрити; канал закриється після відправки.
        _outgoing.Writer.TryWrite(Frame.Empty(MessageType.Close));
        _outgoing.Writer.TryComplete();
    }
}
