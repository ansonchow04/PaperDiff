[CmdletBinding()]
param(
    [switch]$NoGenerate
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

$localDotnet = Join-Path $root '.dotnet\dotnet.exe'
if (Test-Path $localDotnet) {
    $dotnet = $localDotnet
} else {
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $command) { throw '未找到 .NET SDK。' }
    $dotnet = $command.Source
}
$env:DOTNET_ROOT = Split-Path $dotnet
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

if (-not $NoGenerate -and -not (Test-Path 'tests\TestData\paper_old.docx')) {
    $python = Get-Command python -ErrorAction SilentlyContinue
    if (-not $python) {
        throw '测试夹具不存在，且找不到 Python。请运行 tests/generate_test_data.py。'
    }
    & $python.Source 'tests\generate_test_data.py'
    if ($LASTEXITCODE -ne 0) { throw '测试夹具生成失败。' }
}

& $dotnet test 'tests\PaperDiff.Tests\PaperDiff.Tests.csproj' -c Release
if ($LASTEXITCODE -ne 0) { throw '测试失败。' }
