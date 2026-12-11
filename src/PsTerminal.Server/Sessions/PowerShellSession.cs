using System.Text;
using PsTerminal.Protocol;
using PsTerminal.Server.Backends;

namespace PsTerminal.Server.Sessions;

/// <summary>
/// ПАТЕРН BRIDGE — уточнена абстракція: інтерактивна оболонка PowerShell.
/// Під час запуску виконує скрипт ініціалізації, який:
///  • застосовує кольори синтаксичних конструкцій (PSReadLine) з файла налаштувань терміналу
///    і перечитує їх перед кожним запрошенням, якщо файл змінився;
///  • повідомляє терміналу поточну теку (OSC 9;9), щоб нові вкладки/панелі відкривались у ній.
/// </summary>
public sealed class PowerShellSession : TerminalSession
{
    public PowerShellSession(int id, IConsoleBackend backend, SessionRequest request)
        : base(id, backend, request)
    {
    }

    protected override string BuildCommandLine()
    {
        var exe = string.IsNullOrWhiteSpace(Request.Executable) ? "powershell.exe" : Request.Executable;
        var script = BuildInitScript(Request.StartupCommand);
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var extra = string.IsNullOrWhiteSpace(Request.Arguments) ? "" : " " + Request.Arguments;
        return $"{Quote(exe)} -NoLogo -NoExit{extra} -EncodedCommand {encoded}";
    }

    /// <summary>Скрипт сумісний з Windows PowerShell 5.1 і PowerShell 7+.</summary>
    internal static string BuildInitScript(string? startupCommand)
    {
        var sb = new StringBuilder();
        sb.AppendLine("""
            $global:__PsTerm = @{ SyntaxFile = $env:PSTERMINAL_SYNTAX_FILE; Stamp = $null; Prompt = $function:prompt }
            function global:__PsTermApplySyntax {
                $f = $global:__PsTerm.SyntaxFile
                if (-not $f) { return }
                try {
                    if (-not [System.IO.File]::Exists($f)) { return }
                    $t = [System.IO.File]::GetLastWriteTimeUtc($f)
                    if ($global:__PsTerm.Stamp -eq $t) { return }
                    $data = [System.IO.File]::ReadAllText($f) | ConvertFrom-Json
                    foreach ($p in $data.PSObject.Properties) {
                        try { Set-PSReadLineOption -Colors @{ $p.Name = [string]$p.Value } -ErrorAction Stop } catch { }
                    }
                    $global:__PsTerm.Stamp = $t
                } catch { }
            }
            function global:prompt {
                __PsTermApplySyntax
                $loc = $executionContext.SessionState.Path.CurrentLocation
                if ($loc.Provider.Name -eq 'FileSystem') {
                    $e = [string][char]27
                    [Console]::Write($e + ']9;9;"' + $loc.ProviderPath + '"' + $e + '\')
                }
                if ($global:__PsTerm.Prompt) { & $global:__PsTerm.Prompt } else { "PS $loc> " }
            }
            __PsTermApplySyntax
            """);
        if (!string.IsNullOrWhiteSpace(startupCommand))
            sb.AppendLine(startupCommand);
        return sb.ToString();
    }
}
