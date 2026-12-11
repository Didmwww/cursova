using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using PsTerminal.Protocol;

namespace PsTerminal.App.Connection;

/// <summary>
/// КЛІЄНТ-СЕРВЕР: знаходить сервер терміналу або запускає його (PsTerminal.Server.exe лежить поруч)
/// і повертає підключений іменований канал.
/// </summary>
public static class ServerLauncher
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static async Task<NamedPipeClientStream> ConnectAsync(CancellationToken ct)
    {
        var pipe = await TryConnectAsync(400, ct).ConfigureAwait(false);
        if (pipe != null) return pipe;

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            pipe = await TryConnectAsync(200, ct).ConfigureAwait(false);
            if (pipe != null) return pipe;

            StartServer();
            for (int attempt = 0; attempt < 40; attempt++)
            {
                pipe = await TryConnectAsync(250, ct).ConfigureAwait(false);
                if (pipe != null) return pipe;
            }
            throw new IOException("Сервер терміналу не відповідає.");
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<NamedPipeClientStream?> TryConnectAsync(int timeoutMs, CancellationToken ct)
    {
        var pipe = new NamedPipeClientStream(".", ServerEndpoint.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeoutMs, ct).ConfigureAwait(false);
            return pipe;
        }
        catch (TimeoutException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch (IOException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return null;
        }
    }

    private static void StartServer()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, ServerEndpoint.ServerExecutableName);
        if (!File.Exists(exe))
            throw new FileNotFoundException($"Не знайдено сервер терміналу: {exe}");
        var psi = new ProcessStartInfo(exe, "--auto-exit")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        Process.Start(psi)?.Dispose();
    }
}
