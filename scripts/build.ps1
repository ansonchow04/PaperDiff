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
    throw '未找到 .NET SDK。请安装 .NET 10 SDK，或把 SDK 解压到本仓库 .dotnet/ 目录。'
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
        throw '缺少测试夹具，且未找到 Python。请先运行 tests/generate_test_data.py 或安装 Python。'
    }
    Write-Host '生成测试夹具...'
    & $python.Source 'tests\generate_test_data.py'
    if ($LASTEXITCODE -ne 0) { throw '测试夹具生成失败。' }
}

Write-Host '还原解决方案...'
& $dotnet restore PaperDiff.slnx
if ($LASTEXITCODE -ne 0) { throw 'restore 失败。' }

if (-not $SkipTests) {
    Write-Host '运行自动化测试...'
    & $dotnet test tests\PaperDiff.Tests\PaperDiff.Tests.csproj -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw '测试失败，停止发布。' }
}

$dist = Join-Path $root 'dist'
$appOut = Join-Path $dist 'PaperDiff-win-x64'
$cliOut = Join-Path $dist 'PaperDiff-CLI-win-x64'
if (Test-Path $appOut) { Remove-Item $appOut -Recurse -Force }
if ((Test-Path $cliOut) -and -not $SkipCli) { Remove-Item $cliOut -Recurse -Force }
New-Item -ItemType Directory -Force $appOut | Out-Null

Write-Host '发布 PaperDiff 便携单文件...'
& $dotnet publish 'src\PaperDiff.App\PaperDiff.App.csproj' `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:PublishReadyToRun=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $appOut
if ($LASTEXITCODE -ne 0) { throw 'PaperDiff 发布失败。' }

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
    Write-Host '发布 CLI...'
    New-Item -ItemType Directory -Force $cliOut | Out-Null
    & $dotnet publish 'src\PaperDiff.Cli\PaperDiff.Cli.csproj' `
        -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:PublishReadyToRun=false `
        -p:DebugType=None -p:DebugSymbols=false `
        -o $cliOut
    if ($LASTEXITCODE -ne 0) { throw 'CLI 发布失败。' }
    Get-ChildItem $cliOut -Filter '*.pdb' -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force
    Copy-Item 'README.md' $cliOut -Force
    Copy-Item 'LICENSE' $cliOut -Force
    Copy-Item 'THIRD_PARTY_NOTICES.md' $cliOut -Force
}

if (-not $NoZip) {
    $zip = Join-Path $dist 'PaperDiff-0.1.0-win-x64.zip'
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Write-Host '创建便携 zip...'
    Compress-Archive -Path (Join-Path $appOut '*') -DestinationPath $zip -CompressionLevel Optimal
}

Write-Host ''
Write-Host '构建完成：'
Get-ChildItem $appOut | Select-Object Name, Length | Format-Table -AutoSize
if (Test-Path $cliOut) {
    Get-ChildItem $cliOut | Select-Object Name, Length | Format-Table -AutoSize
}
if (-not $NoZip) {
    Get-Item (Join-Path $dist 'PaperDiff-0.1.0-win-x64.zip') | Select-Object FullName, Length | Format-List
}
