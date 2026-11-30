[CmdletBinding()]
param(
    [int]$Iterations = 5
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

$localDotnet = Join-Path $root '.dotnet\dotnet.exe'
if (Test-Path $localDotnet) { $dotnet = $localDotnet } else {
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $command) { throw '未找到 .NET SDK。' }
    $dotnet = $command.Source
}
$env:DOTNET_ROOT = Split-Path $dotnet
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"

if (-not (Test-Path 'tests\TestData\perf_old.docx')) {
    throw '缺少性能测试夹具，请先运行 tests/generate_test_data.py。'
}

& $dotnet build 'src\PaperDiff.Cli\PaperDiff.Cli.csproj' -c Release
if ($LASTEXITCODE -ne 0) { throw 'CLI Release 构建失败。' }
$cli = Join-Path $root 'src\PaperDiff.Cli\bin\Release\net10.0\PaperDiff.Cli.exe'

$output = @()
$output += "PaperDiff benchmark"
$output += "Timestamp: $((Get-Date).ToString('O'))"
$output += "OS: $([System.Environment]::OSVersion.VersionString)"
$output += "CPU: $((Get-CimInstance Win32_Processor).Name)"
$output += "Memory: $([Math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB, 1)) GB"
$output += "Iterations: $Iterations"
$output += ''
$output += '=== Comprehensive paper ==='
$output += (& $cli benchmark 'tests\TestData\paper_old.docx' 'tests\TestData\paper_new.docx' --iterations $Iterations 2>&1 | Out-String)
$output += '=== 30-page approximation ==='
$output += (& $cli benchmark 'tests\TestData\perf_old.docx' 'tests\TestData\perf_new.docx' --iterations $Iterations 2>&1 | Out-String)

$text = $output -join "`r`n"
Write-Host $text
$outFile = Join-Path $root 'docs\PERFORMANCE_RAW.txt'
[System.IO.File]::WriteAllText($outFile, $text, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Raw results written to $outFile"
