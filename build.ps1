<#
.SYNOPSIS
    Збирає PS Terminal (клієнт + сервер) і запускає тести.
.EXAMPLE
    .\build.ps1                  # Debug-збірка і тести
    .\build.ps1 -Configuration Release -SkipTests
    .\build.ps1 -Run             # зібрати і одразу запустити термінал
#>
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [switch]$SkipTests,
    [switch]$Run
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

Write-Host "==> Збирання ($Configuration)" -ForegroundColor Cyan
dotnet build PsTerminal.sln -c $Configuration -nologo
if ($LASTEXITCODE -ne 0) { throw 'Збирання завершилося з помилкою.' }

if (-not $SkipTests) {
    Write-Host '==> Тести' -ForegroundColor Cyan
    dotnet test PsTerminal.sln -c $Configuration --no-build -nologo
    if ($LASTEXITCODE -ne 0) { throw 'Тести не пройшли.' }
}

$exe = Join-Path $PSScriptRoot "bin\$Configuration\PsTerminal.exe"
Write-Host "==> Готово: $exe" -ForegroundColor Green
if ($Run) { Start-Process $exe }
