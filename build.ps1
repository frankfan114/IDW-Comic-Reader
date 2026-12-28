[CmdletBinding()]
param([switch]$Test, [string]$Library, [switch]$Format, [switch]$VerifyPages)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src = Join-Path $root 'src'
$bin = Join-Path $root 'bin'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$winmd = Join-Path $env:WINDIR 'System32\WinMetadata'
$installed = @(& dotnet --list-sdks)
if (-not $installed -or $installed[-1] -notmatch '^(\S+) \[(.+)\]') { throw 'Install the .NET SDK first.' }
$compiler = Join-Path (Join-Path $Matches[2] $Matches[1]) 'Roslyn\bincore\csc.dll'
$null = New-Item -Path $bin -ItemType Directory -Force
if ($Format) {
    & dotnet format whitespace $root --folder --exclude bin obj --verbosity quiet
    if ($LASTEXITCODE) { throw 'Format failed' }
}
$refs = @('mscorlib','System','System.Core','System.Xml','System.Xml.Linq','System.Xaml','System.Web.Extensions','System.Windows.Forms','System.Drawing','System.IO.Compression','System.IO.Compression.FileSystem','WPF\PresentationFramework','WPF\PresentationCore','WPF\WindowsBase','System.Runtime','System.Runtime.InteropServices.WindowsRuntime')
$flags = @('/nologo','/noconfig','/nostdlib+','/platform:x64','/optimize+','/debug-','/deterministic+','/langversion:10','/codepage:65001','/warn:4',"/resource:$src\Reader.xaml,View.xaml","/resource:$src\Tablet.html,Tablet.html","/resource:$src\TabletOffline.js,TabletOffline.js","/resource:$root\guides\default.xml,DefaultOrder.xml")
foreach ($ref in $refs) { $flags += "/reference:$framework\$ref.dll" }
foreach ($ref in @('Foundation','Storage','Data','System','Graphics','Networking')) { $flags += "/reference:$winmd\Windows.$ref.winmd" }
$sources = @(Get-ChildItem -LiteralPath $src -Filter '*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName })
& dotnet $compiler @flags  '/target:winexe' "/win32manifest:$src\app.manifest" "/win32icon:$src\book.ico" "/out:$bin\IDW漫画阅读器.exe" @sources
if ($LASTEXITCODE) { throw 'Compilation failed' }
Write-Host "Built $bin\IDW漫画阅读器.exe"
if ($Test -or $Library) {
    & dotnet $compiler @flags '/target:exe' '/main:ReaderTests' "/out:$bin\Tests.exe" @sources "$root\tests\ReaderTests.cs"
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    $testArgs = @()
    if ($Library) { $testArgs += $Library }
    if ($VerifyPages -and $Library) { $testArgs += '--verify-pages' }
    & "$bin\Tests.exe" @testArgs
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
