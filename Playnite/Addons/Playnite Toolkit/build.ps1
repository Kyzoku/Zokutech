# Builds Playnite Toolkit with the C# compiler that ships with Windows (.NET Framework 4.x),
# so no Visual Studio or .NET SDK is needed. Produces PlayniteToolkit_<version>.pext next to this script.
#
#   .\build.ps1                                   (uses C:\Portable Files\Playnite)
#   .\build.ps1 -PlayniteDir "D:\Some\Playnite"

param(
    [string]$PlayniteDir = "C:\Portable Files\Playnite"
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

function Fail($msg) {
    Write-Host ""
    Write-Host "BUILD FAILED: $msg" -ForegroundColor Red
    exit 1
}

# --- find Playnite (the folder with Playnite.DesktopApp.exe holds Playnite.SDK.dll and Newtonsoft.Json.dll)
if (-not (Test-Path $PlayniteDir)) { Fail "Playnite folder not found: $PlayniteDir  (run: .\build.ps1 -PlayniteDir ""path\to\Playnite"")" }
$exe = Get-ChildItem -Path $PlayniteDir -Filter 'Playnite.DesktopApp.exe' -Recurse -Depth 2 -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $exe) { Fail "Playnite.DesktopApp.exe not found under $PlayniteDir" }
$pn = $exe.DirectoryName
$sdk = Join-Path $pn 'Playnite.SDK.dll'
$json = Join-Path $pn 'Newtonsoft.Json.dll'
foreach ($f in @($sdk, $json)) { if (-not (Test-Path $f)) { Fail "Missing $f" } }
Write-Host "Playnite:  $pn"

# --- compiler + framework references
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path $fw)) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { Fail "csc.exe not found in $fw" }
Write-Host "Compiler:  $csc"

$refs = @(
    $sdk, $json,
    (Join-Path $fw 'WPF\PresentationFramework.dll'),
    (Join-Path $fw 'WPF\PresentationCore.dll'),
    (Join-Path $fw 'WPF\WindowsBase.dll'),
    (Join-Path $fw 'System.Xaml.dll'),
    (Join-Path $fw 'System.Net.Http.dll'),
    (Join-Path $fw 'System.Security.dll'),
    (Join-Path $fw 'System.IO.Compression.dll'),
    (Join-Path $fw 'System.IO.Compression.FileSystem.dll'),
    (Join-Path $fw 'Microsoft.VisualBasic.dll'),
    (Join-Path $fw 'System.dll'),
    (Join-Path $fw 'System.Core.dll')
)
# Facades some Playnite builds reference; added only if present.
foreach ($opt in @('System.Runtime.dll', 'netstandard.dll')) {
    $p = Join-Path $fw $opt
    if (Test-Path $p) { $refs += $p }
}
foreach ($r in $refs) { if (-not (Test-Path $r)) { Fail "Missing reference $r" } }

# --- compile
$bin = Join-Path $here 'bin'
if (Test-Path $bin) { Remove-Item $bin -Recurse -Force }
New-Item -ItemType Directory -Path $bin | Out-Null

$sources = Get-ChildItem -Path (Join-Path $here 'src') -Filter '*.cs' | ForEach-Object { $_.FullName }
$cscArgs = @('/nologo', '/target:library', '/optimize+', '/nowarn:1701,1702,1591,618',
             ('/out:' + (Join-Path $bin 'PlayniteToolkit.dll')))
foreach ($r in $refs) { $cscArgs += ('/reference:' + $r) }
$cscArgs += $sources

Write-Host ""
Write-Host "Compiling..."
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { Fail "compiler errors above (copy them to Claude)" }

# --- package (.pext = zip)
Copy-Item (Join-Path $here 'extension.yaml') $bin
Copy-Item (Join-Path $here 'icon.png') $bin

$version = (Select-String -Path (Join-Path $here 'extension.yaml') -Pattern '^Version:\s*(.+)$').Matches[0].Groups[1].Value.Trim()
$pext = Join-Path $here ("PlayniteToolkit_" + $version + ".pext")
if (Test-Path $pext) { Remove-Item $pext -Force }

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($bin, $pext)

Write-Host ""
Write-Host "Built: $pext" -ForegroundColor Green
Write-Host "Drag it onto Playnite (or double-click it) to install, then restart Playnite."
