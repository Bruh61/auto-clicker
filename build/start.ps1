<#
.SYNOPSIS
    Startet Advanced Auto Clicker direkt aus dem Repository.

.DESCRIPTION
    Baut die App bei Bedarf (Release, inkrementell – nach dem ersten Mal nur wenige Sekunden) und startet sie.
    Ist kein .NET SDK installiert, wird stattdessen die portable exe aus artifacts\portable gestartet, falls vorhanden.
    Läuft die App bereits, holt ein erneuter Start nur das vorhandene Fenster nach vorne.

.PARAMETER NoBuild
    Nicht bauen, den zuletzt gebauten Stand starten.
#>
param([switch]$NoBuild)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\AutoClicker.App\AutoClicker.App.csproj'
$outDir = Join-Path $root 'src\AutoClicker.App\bin\Release\net10.0-windows\win-x64'
$exe = Join-Path $outDir 'AdvancedAutoClicker.exe'
$portableExe = Join-Path $root 'artifacts\portable\AdvancedAutoClicker.exe'

function Test-DotnetSdk {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { return $false }
    $sdks = & dotnet --list-sdks 2>$null
    return [bool]($sdks | Where-Object { $_ -match '^10\.' })
}

if (-not $NoBuild) {
    if (Test-DotnetSdk) {
        Write-Host 'Baue Advanced Auto Clicker (Release) ...' -ForegroundColor DarkYellow
        & dotnet build $project -c Release -nologo -v quiet
        if ($LASTEXITCODE -ne 0) { throw "Build fehlgeschlagen (Exit-Code $LASTEXITCODE)." }
    }
    elseif (Test-Path $portableExe) {
        $exe = $portableExe
    }
    else {
        throw 'Kein .NET 10 SDK gefunden und keine portable Version unter artifacts\portable. ' +
              'Installiere das SDK von https://dotnet.microsoft.com/download/dotnet/10.0 oder lade die portable ZIP.'
    }
}

if (-not (Test-Path $exe)) {
    if (Test-Path $portableExe) { $exe = $portableExe }
    else { throw "Keine gebaute App gefunden ($exe). Ohne -NoBuild starten." }
}

Write-Host "Starte $exe" -ForegroundColor Green
Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe)
