using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static PsTerminal.Server.Backends.NativeMethods;

namespace PsTerminal.Server.Backends;

/// <summary>
/// ПАТЕРН BRIDGE — конкретна реалізація: псевдоконсоль Windows (ConPTY, Windows 10 1809+).
/// Процес «думає», що працює у звичайній консолі; увесь вивід приходить як потік VT-послідовностей,
/// а введення ми передаємо так само VT-послідовностями. Так працюють Windows Terminal, VS Code тощо.
/// </summary>
public sealed class ConPtyBackend : IConsoleBackend
{
    private readonly object _sync = new();
    private IntPtr _hPC;
    private IntPtr _hProcess;
    private IntPtr _hThread;
    private FileStream? _input;
    private FileStream? _output;
    private Task<int>? _exitTask;
    private bool _disposed;

    public string Name => "ConPTY";
    public int ProcessId { get; private set; }

    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763);

    public void Start(ProcessStartSpec spec, int columns, int rows)
    {
        if (!CreatePipe(out var inputRead, out var inputWrite, IntPtr.Zero, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe (input)");
        if (!CreatePipe(out var outputRead, out var outputWrite, IntPtr.Zero, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe (output)");

        int hr = CreatePseudoConsole(ToCoord(columns, rows), inputRead, outputWrite, 0, out _hPC);
        // Псевдоконсоль має власні копії цих дескрипторів.
        inputRead.Dispose();
        outputWrite.Dispose();
        if (hr != 0)
        {
            inputWrite.Dispose();
            outputRead.Dispose();
            throw new Win32Exception(hr, "CreatePseudoConsole");
        }

        IntPtr attrSize = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
        IntPtr attrList = Marshal.AllocHGlobal(attrSize);
        IntPtr commandLine = IntPtr.Zero;
        IntPtr environment = IntPtr.Zero;
        try
        {
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "InitializeProcThreadAttributeList");
            if (!UpdateProcThreadAttribute(attrList, 0, PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, _hPC,
                    (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "UpdateProcThreadAttribute");

            var si = new STARTUPINFOEX();
            si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            // Порожні стандартні дескриптори + цей прапорець: дочірній процес гарантовано
            // отримає ввід/вивід псевдоконсолі, а не (можливо перенаправлені) дескриптори сервера.
            si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
            si.lpAttributeList = attrList;

            commandLine = Marshal.StringToHGlobalUni(spec.CommandLine);
            environment = Marshal.StringToHGlobalUni(BuildEnvironmentBlock(spec.Environment));
            string? cwd = !string.IsNullOrWhiteSpace(spec.WorkingDirectory) && Directory.Exists(spec.WorkingDirectory)
                ? spec.WorkingDirectory
                : null;

            if (!CreateProcess(null, commandLine, IntPtr.Zero, IntPtr.Zero, false,
                    EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT, environment, cwd,
                    ref si, out var pi))
            {
                int err = Marshal.GetLastWin32Error();
                ClosePseudoConsole(_hPC);
                _hPC = IntPtr.Zero;
                inputWrite.Dispose();
                outputRead.Dispose();
                throw new Win32Exception(err, $"Не вдалося запустити: {spec.CommandLine}");
            }

            _hProcess = pi.hProcess;
            _hThread = pi.hThread;
            ProcessId = pi.dwProcessId;
        }
        finally
        {
            DeleteProcThreadAttributeList(attrList);
            Marshal.FreeHGlobal(attrList);
            if (commandLine != IntPtr.Zero) Marshal.FreeHGlobal(commandLine);
            if (environment != IntPtr.Zero) Marshal.FreeHGlobal(environment);
        }

        _input = new FileStream(inputWrite, FileAccess.Write, 1, false);
        _output = new FileStream(outputRead, FileAccess.Read, 1, false);
        _exitTask = CreateExitTask(_hProcess);
    }

    public void WriteInput(ReadOnlySpan<byte> data)
    {
        var input = _input;
        if (input is null || data.IsEmpty) return;
        lock (_sync)
        {
            input.Write(data);
            input.Flush();
        }
    }

    public void Resize(int columns, int rows)
    {
        lock (_sync)
        {
            if (_hPC != IntPtr.Zero)
                ResizePseudoConsole(_hPC, ToCoord(columns, rows));
        }
    }

    public async Task PumpOutputAsync(Func<ReadOnlyMemory<byte>, Task> onData, CancellationToken ct)
    {
        var output = _output ?? throw new InvalidOperationException("Процес не запущено");
        var buffer = new byte[64 * 1024];
        while (!ct.IsCancellationRequested)
        {
            int n;
            try
            {
                // Анонімні канали не підтримують overlapped I/O — читаємо в пулі потоків.
                n = await Task.Run(() => output.Read(buffer, 0, buffer.Length), CancellationToken.None).ConfigureAwait(false);
            }
            catch (IOException) { break; }
            catch (ObjectDisposedException) { break; }
            if (n <= 0) break;
            await onData(buffer.AsMemory(0, n)).ConfigureAwait(false);
        }
    }

    public Task<int> WaitForExitAsync() => _exitTask ?? Task.FromResult(-1);

    public void CloseConsole()
    {
        IntPtr hpc;
        lock (_sync)
        {
            hpc = _hPC;
            _hPC = IntPtr.Zero;
        }
        // ClosePseudoConsole завершує conhost і всі приєднані до нього процеси;
        // після цього канал виводу отримує EOF.
        if (hpc != IntPtr.Zero) ClosePseudoConsole(hpc);
    }

    public void Terminate()
    {
        CloseConsole();
        if (_hProcess != IntPtr.Zero && WaitForSingleObject(_hProcess, 0) == WAIT_TIMEOUT)
            TerminateProcess(_hProcess, 1);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Terminate();
        try { _input?.Dispose(); } catch { }
        try { _output?.Dispose(); } catch { }
        if (_hThread != IntPtr.Zero) CloseHandle(_hThread);
        // Дескриптор процесу закриваємо після того, як задача очікування завершиться.
        var h = _hProcess;
        _hProcess = IntPtr.Zero;
        if (h != IntPtr.Zero)
        {
            if (_exitTask is { IsCompleted: false } t)
                t.ContinueWith(_ => CloseHandle(h), TaskScheduler.Default);
            else
                CloseHandle(h);
        }
    }

    private static Task<int> CreateExitTask(IntPtr hProcess)
    {
        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitHandle = new ProcessWaitHandle(hProcess);
        RegisteredWaitHandle? registration = null;
        registration = ThreadPool.RegisterWaitForSingleObject(waitHandle, (_, _) =>
        {
            int code = GetExitCodeProcess(hProcess, out uint exit) ? unchecked((int)exit) : -1;
            registration?.Unregister(null);
            waitHandle.Dispose();
            tcs.TrySetResult(code);
        }, null, Timeout.Infinite, executeOnlyOnce: true);
        return tcs.Task;
    }

    private static COORD ToCoord(int columns, int rows) => new()
    {
        X = (short)Math.Clamp(columns, 2, short.MaxValue),
        Y = (short)Math.Clamp(rows, 1, short.MaxValue),
    };

    /// <summary>Блок середовища у форматі CreateProcess: "K=V\0K=V\0\0" (відсортований).</summary>
    internal static string BuildEnvironmentBlock(IReadOnlyDictionary<string, string> extra)
    {
        var env = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
            env[(string)e.Key] = (string?)e.Value ?? "";
        foreach (var (k, v) in extra)
            env[k] = v;

        var sb = new StringBuilder();
        foreach (var (k, v) in env)
        {
            if (string.IsNullOrEmpty(k) || k.Contains('=') && !k.StartsWith('=')) continue;
            sb.Append(k).Append('=').Append(v).Append('\0');
        }
        sb.Append('\0');
        return sb.ToString();
    }

    /// <summary>WaitHandle над дескриптором процесу (не володіє ним).</summary>
    private sealed class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(IntPtr handle)
        {
            SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: false);
        }
    }
}
