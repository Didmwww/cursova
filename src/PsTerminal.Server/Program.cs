using System.Text;
using PsTerminal.Protocol;
using PsTerminal.Server;
using PsTerminal.Server.Sessions;

// Сервер терміналу PowerShell.
//   PsTerminal.Server.exe               — працює, доки його не зупинять (Ctrl+C), журнал у консолі
//   PsTerminal.Server.exe --auto-exit   — так його запускає клієнт: завершується без клієнтів
//   PsTerminal.Server.exe --backend pipes — замість ConPTY використовувати перенаправлені канали
try { Console.OutputEncoding = Encoding.UTF8; } catch { }

bool autoExit = args.Contains("--auto-exit", StringComparer.OrdinalIgnoreCase);
int backendIndex = Array.FindIndex(args, a => a.Equals("--backend", StringComparison.OrdinalIgnoreCase));
bool forcePipes = backendIndex >= 0 && backendIndex + 1 < args.Length
                  && args[backendIndex + 1].Equals("pipes", StringComparison.OrdinalIgnoreCase);

using var mutex = new Mutex(true, ServerEndpoint.MutexName, out bool createdNew);
if (!createdNew)
{
    Console.WriteLine("Сервер PS Terminal уже запущено для цього користувача.");
    return 0;
}

var log = new ServerLog(toFile: true);
log.Info($"PS Terminal Server {typeof(TerminalServer).Assembly.GetName().Version} (PID {Environment.ProcessId}), backend: {(forcePipes ? "pipes" : "ConPTY")}");

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var server = new TerminalServer(ServerEndpoint.PipeName, new SessionFactory(forcePipes), log,
    autoExit ? TimeSpan.FromSeconds(20) : null);
await server.RunAsync(cts.Token);
log.Info("Сервер зупинено.");
return 0;
