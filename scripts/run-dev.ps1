param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Arguments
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

& $dotnet run --project 'src\PaperDiff.App\PaperDiff.App.csproj' -- @Arguments
