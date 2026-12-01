# Keep this file ASCII-only. Windows PowerShell 5.1 reads BOM-less UTF-8 as ANSI
# and can corrupt non-ASCII string literals into parse errors.
[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$SkipCli,
    [switch]$NoZip
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

function Resolve-Dotnet {
    $local = Join-Path $root '.dotnet\dotnet.exe'
    if (Test-Path $local) { return $local }
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    throw 'No .NET SDK found. Install .NET 10 SDK or extract it to the repository .dotnet/ directory.'
}

$dotnet = Resolve-Dotnet
$dotnetRoot = Split-Path $dotnet
$env:DOTNET_ROOT = $dotnetRoot
$env:PATH = "$dotnetRoot;$env:PATH"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

if (-not (Test-Path 'tests\TestData\paper_old.docx')) {
    $python = Get-Command python -ErrorAction SilentlyContinue
    if (-not $python) {
        throw 'Test fixtures are missing and Python was not found. Run tests/generate_test_data.py first.'
    }
    Write-Host 'Generating test fixtures...'
    & $python.Source 'tests\generate_test_data.py'
    if ($LASTEXITCODE -ne 0) { throw 'Test fixture generation failed.' }
}

Write-Host 'Restoring solution...'
& $dotnet restore PaperDiff.slnx
if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }

if (-not $SkipTests) {
    Write-Host 'Running automated tests...'
    & $dotnet test tests\PaperDiff.Tests\PaperDiff.Tests.csproj -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed; publishing aborted.' }
}

$dist = Join-Path $root 'dist'
$appOut = Join-Path $dist 'PaperDiff-win-x64'
$cliOut = Join-Path $dist 'PaperDiff-CLI-win-x64'
if (Test-Path $appOut) { Remove-Item $appOut -Recurse -Force }
if ((Test-Path $cliOut) -and -not $SkipCli) { Remove-Item $cliOut -Recurse -Force }
New-Item -ItemType Directory -Force $appOut | Out-Null

Write-Host 'Publishing portable single-file PaperDiff...'
& $dotnet publish 'src\PaperDiff.App\PaperDiff.App.csproj' `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:PublishReadyToRun=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $appOut
if ($LASTEXITCODE -ne 0) { throw 'PaperDiff publish failed.' }

Get-ChildItem $appOut -Filter '*.pdb' -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force
Copy-Item 'README.md' $appOut -Force
Copy-Item 'LICENSE' $appOut -Force
Copy-Item 'THIRD_PARTY_NOTICES.md' $appOut -Force
$docsOut = Join-Path $appOut 'docs'
New-Item -ItemType Directory -Force $docsOut | Out-Null
New-Item -ItemType Directory -Force (Join-Path $docsOut 'screenshots') | Out-Null
Copy-Item 'docs\*.md' $docsOut -Force
Copy-Item 'docs\screenshots\*.png' (Join-Path $docsOut 'screenshots') -Force

if (-not $SkipCli) {
    Write-Host 'Publishing CLI...'
    New-Item -ItemType Directory -Force $cliOut | Out-Null
    & $dotnet publish 'src\PaperDiff.Cli\PaperDiff.Cli.csproj' `
        -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:PublishReadyToRun=false `
        -p:DebugType=None -p:DebugSymbols=false `
        -o $cliOut
    if ($LASTEXITCODE -ne 0) { throw 'CLI publish failed.' }
    Get-ChildItem $cliOut -Filter '*.pdb' -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force
    Copy-Item 'README.md' $cliOut -Force
    Copy-Item 'LICENSE' $cliOut -Force
    Copy-Item 'THIRD_PARTY_NOTICES.md' $cliOut -Force
}

if (-not $NoZip) {
    $zip = Join-Path $dist 'PaperDiff-0.2.0-win-x64.zip'
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Write-Host 'Creating portable zip...'
    Compress-Archive -Path (Join-Path $appOut '*') -DestinationPath $zip -CompressionLevel Optimal
}

Write-Host ''
Write-Host 'Build completed:'
Get-ChildItem $appOut | Select-Object Name, Length | Format-Table -AutoSize
if (Test-Path $cliOut) {
    Get-ChildItem $cliOut | Select-Object Name, Length | Format-Table -AutoSize
}
if (-not $NoZip) {
    Get-Item (Join-Path $dist 'PaperDiff-0.2.0-win-x64.zip') | Select-Object FullName, Length | Format-List
}
