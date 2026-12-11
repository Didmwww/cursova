<#
.SYNOPSIS
    Публікує PS Terminal (PsTerminal.exe + PsTerminal.Server.exe) в одну теку, готову до копіювання.
.DESCRIPTION
    За замовчуванням збірка залежить від встановленого .NET 10 Desktop Runtime.
    З ключем -SelfContained середовище виконання .NET включається в теку (працює без встановленого .NET).
.EXAMPLE
    .\publish.ps1
    .\publish.ps1 -SelfContained -Output D:\Apps\PsTerminal
#>
param(
    [string]$Output = (Join-Path $PSScriptRoot 'publish\PsTerminal'),
    [switch]$SelfContained,
    [ValidateSet('win-x64', 'win-arm64', 'win-x86')]
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$common = @('-c', 'Release', '-o', $Output, '-nologo', '-p:DebugType=none')
if ($SelfContained) { $common += @('-r', $Runtime, '--self-contained', 'true') }
else { $common += @('--self-contained', 'false') }

foreach ($project in 'src\PsTerminal.Server\PsTerminal.Server.csproj', 'src\PsTerminal.App\PsTerminal.App.csproj') {
    Write-Host "==> Публікація $project" -ForegroundColor Cyan
    dotnet publish $project @common
    if ($LASTEXITCODE -ne 0) { throw "Не вдалося опублікувати $project" }
}

Write-Host "==> Готово: $(Join-Path $Output 'PsTerminal.exe')" -ForegroundColor Green
