<#
.SYNOPSIS
  Baut die Konsolen-Variante nach bin\test und führt den Selbsttest aus.
  Ohne -Gruppe alle Prüfungen, mit -Gruppe 2/5 nur einen Teil (Einteilung: src\SelfTestPlan.cs).
#>
param(
    [string]$Gruppe = ""
)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "$env:ProgramFiles\dotnet\dotnet.exe" }

& $dotnet build TRX-Manager.csproj -c Release -p:OutputType=Exe -o bin\test --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build (Test) fehlgeschlagen.' }
if ($Gruppe) { $test = & .\bin\test\TRX-Manager.exe --selftest $Gruppe; $ende = "SELFTEST TEIL $Gruppe OK" }
else { $test = & .\bin\test\TRX-Manager.exe --selftest; $ende = 'SELFTEST OK' }
$code = $LASTEXITCODE
$test | Where-Object { $_ -match 'FEHLER|False|^Dauer |^DTMF' } | ForEach-Object { Write-Host "   $_" }
$test | Select-Object -Last 4 | ForEach-Object { Write-Host "   $_" }
if ($code -ne 0 -or -not ($test -contains $ende)) { throw 'Selbsttest fehlgeschlagen.' }
