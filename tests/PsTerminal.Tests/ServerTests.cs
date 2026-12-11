using System.IO.Pipes;
using System.Text;
using PsTerminal.Core.Theming;
using PsTerminal.Protocol;
using PsTerminal.Server;
using PsTerminal.Server.Commands;
using PsTerminal.Server.Sessions;

namespace PsTerminal.Tests;

public class ServerTests
{
    [Fact]
    public async Task Frame_Roundtrip()
    {
        using var ms = new MemoryStream();
        await FrameCodec.WriteAsync(ms, Frame.Resize(120, 30));
        await FrameCodec.WriteAsync(ms, Frame.Text(MessageType.Input, "dir\r"));
        ms.Position = 0;
        var a = await FrameCodec.ReadAsync(ms);
        var b = await FrameCodec.ReadAsync(ms);
        Assert.Equal((120, 30), a!.ReadResize());
        Assert.Equal("dir\r", b!.ReadText());
        Assert.Null(await FrameCodec.ReadAsync(ms));
    }

    [Fact]
    public void Commands_Are_Created_From_Frames()
    {
        Assert.IsType<InputCommand>(SessionCommandFactory.FromFrame(Frame.Text(MessageType.Input, "x")));
        Assert.IsType<ResizeCommand>(SessionCommandFactory.FromFrame(Frame.Resize(80, 25)));
        Assert.True(SessionCommandFactory.FromFrame(Frame.Empty(MessageType.Close))!.EndsSession);
    }

    [Fact]
    public void Quote_Follows_Windows_Rules()
    {
        Assert.Equal("abc", TerminalSession.Quote("abc"));
        Assert.Equal("\"a b\"", TerminalSession.Quote("a b"));
        Assert.Equal("\"C:\\My Dir\\\\\"", TerminalSession.Quote("C:\\My Dir\\"));
    }

    [Fact]
    public void Syntax_Scheme_Generates_PsReadLine_Escapes()
    {
        var f = new CampbellThemeFactory();
        var scheme = f.CreateSyntaxScheme().WithOverrides(new Dictionary<string, string> { ["Command"] = "#FF8000" });
        var palette = f.CreatePalette();
        Assert.Equal("\u001b[38;2;255;128;0m", scheme.ToEscapeSequence(SyntaxToken.Command, palette));
        Assert.Equal("\u001b[90m", scheme.ToEscapeSequence(SyntaxToken.Parameter, palette));
        Assert.Contains("\"Command\"", scheme.ToPsReadLineJson(palette));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Server_Runs_Executable_And_Reports_Exit(bool pipes)
    {
        var output = await RunSessionAsync(new SessionRequest
        {
            Kind = SessionKind.Executable,
            Executable = "cmd.exe",
            Arguments = "/c echo hello-from-server",
            Columns = 80,
            Rows = 24,
        }, null, pipes);
        Assert.Contains("hello-from-server", output.Text);
        Assert.Equal(0, output.ExitCode);
    }

    [Fact]
    public async Task Server_Runs_PowerShell_Interactively()
    {
        var output = await RunSessionAsync(new SessionRequest
        {
            Kind = SessionKind.PowerShell,
            Executable = "powershell.exe",
            Columns = 100,
            Rows = 30,
        }, "Write-Output ('psterm-' + (6*7))\rexit 3\r", pipes: false);
        Assert.Contains("psterm-42", output.Text);
        Assert.Equal(3, output.ExitCode);
    }

    private static async Task<(string Text, int ExitCode)> RunSessionAsync(SessionRequest request, string? input, bool pipes)
    {
        var pipeName = "PsTerminal.Test." + Guid.NewGuid().ToString("N");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var server = new TerminalServer(pipeName, new SessionFactory(pipes), new ServerLog(false), null);
        var serverTask = server.RunAsync(cts.Token);

        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(5000, cts.Token);
        await FrameCodec.WriteAsync(client, Frame.Json(MessageType.CreateSession, request), cts.Token);
        var created = await FrameCodec.ReadAsync(client, cts.Token);
        Assert.Equal(MessageType.SessionCreated, created!.Type);

        if (input != null)
        {
            await Task.Delay(1500, cts.Token);
            await FrameCodec.WriteAsync(client, Frame.Text(MessageType.Input, input), cts.Token);
        }

        var text = new StringBuilder();
        int exit = int.MinValue;
        while (true)
        {
            var frame = await FrameCodec.ReadAsync(client, cts.Token);
            if (frame is null) break;
            if (frame.Type == MessageType.Output) text.Append(frame.ReadText());
            if (frame.Type == MessageType.Exited)
            {
                exit = frame.ReadInt32();
                break;
            }
        }
        cts.Cancel();
        try { await serverTask; } catch (OperationCanceledException) { }
        return (text.ToString(), exit);
    }
}
