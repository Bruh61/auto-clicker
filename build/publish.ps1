<#
.SYNOPSIS
    Builds, tests and packages Advanced Auto Clicker.

.DESCRIPTION
    Produces under ./artifacts:
      release/   framework-dependent Release x64 build (needs the .NET 10 Desktop Runtime)
      portable/  self-contained single-file exe + portable.txt (no runtime needed, settings next to the exe)
      AdvancedAutoClicker-<version>-portable-win-x64.zip
      installer/ Inno Setup installer, only if ISCC.exe (Inno Setup 6) is installed

.PARAMETER SkipTests
    Skip the unit and integration tests.
#>
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root 'src\AutoClicker.App\AutoClicker.App.csproj'
$sln = Join-Path $root 'AdvancedAutoClicker.slnx'
$out = Join-Path $root 'artifacts'

function Invoke-Step([string]$name, [scriptblock]$block) {
    Write-Host "==> $name" -ForegroundColor DarkYellow
    & $block
    if ($LASTEXITCODE -ne 0) { throw "$name failed (exit code $LASTEXITCODE)" }
}

if (Test-Path $out) { Remove-Item $out -Recurse -Force }

Invoke-Step 'Build (Release x64)' { dotnet build $sln -c Release -nologo -v minimal }
if (-not $SkipTests) {
    Invoke-Step 'Tests' { dotnet test $sln -c Release --no-build -nologo -v minimal }
}

Invoke-Step 'Publish framework-dependent' {
    dotnet publish $app -c Release -r win-x64 --self-contained false -o (Join-Path $out 'release') -nologo -v minimal
}

$portable = Join-Path $out 'portable'
Invoke-Step 'Publish portable (self-contained single file)' {
    dotnet publish $app -c Release -r win-x64 --self-contained true -o $portable -nologo -v minimal `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:DebugType=embedded
}
Set-Content -Path (Join-Path $portable 'portable.txt') -Encoding utf8 -Value @'
Solange diese Datei neben AdvancedAutoClicker.exe liegt, speichert das Programm Einstellungen,
Profile und Logs im Unterordner "Data" statt in %APPDATA%.
While this file sits next to AdvancedAutoClicker.exe, settings, profiles and logs are stored in
the "Data" sub folder instead of %APPDATA%.
'@
Copy-Item (Join-Path $root 'README.md'), (Join-Path $root 'docs\LIMITATIONS.md') $portable

$version = (Get-Item (Join-Path $portable 'AdvancedAutoClicker.exe')).VersionInfo.ProductVersion -replace '\+.*$', ''
$zip = Join-Path $out "AdvancedAutoClicker-$version-portable-win-x64.zip"
Compress-Archive -Path (Join-Path $portable '*') -DestinationPath $zip
Write-Host "Portable zip: $zip"

$iscc = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

if ($iscc) {
    Invoke-Step 'Installer (Inno Setup)' {
        & $iscc "/DAppVersion=$version" "/DSourceDir=$portable" "/O$(Join-Path $out 'installer')" (Join-Path $PSScriptRoot 'installer.iss')
    }
} else {
    Write-Host 'Inno Setup 6 (ISCC.exe) not found - installer skipped. Install it from https://jrsoftware.org/isinfo.php and rerun.' -ForegroundColor Yellow
}

Write-Host 'Done.' -ForegroundColor Green
