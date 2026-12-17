# 离线生产语义批量：按文件名中括号内容改名（GUI 批量测试不使用此改名规则）
#   powershell -ExecutionPolicy Bypass -File scripts\run_batch.ps1
param(
    [string]$Recipe = "",
    [string]$Raw = "",
    [string]$Out = "",
    [string]$Pattern = "*.bmp",
    [string]$Ext = ".png",
    [int]$NameBracket = 4,
    [int]$Limit = 0
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$workspace = Split-Path -Parent (Split-Path -Parent $root)
$v0 = Join-Path $workspace "Algorithms\undistortion_standaloneV0"

if ([string]::IsNullOrWhiteSpace($Recipe)) { $Recipe = Join-Path $root "data\recipes\botong25_5120x4096.bin" }
if ([string]::IsNullOrWhiteSpace($Raw)) { $Raw = Join-Path $v0 "demo\raw" }
if ([string]::IsNullOrWhiteSpace($Out)) { $Out = Join-Path $root "data\tmp\batch" }

foreach ($p in @($Recipe, $Raw)) {
    if (-not (Test-Path $p)) { throw "输入不存在: $p" }
}

dotnet build (Join-Path $root "csharp\Undistortion.sln") -c Release --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "C# 构建失败" }
. (Join-Path $PSScriptRoot "_env.ps1")

$exe = Join-Path $root "csharp\Undistortion.Tools\bin\Release\net8.0\Undistortion.Tools.exe"
$args = @("batch", "--recipe", $Recipe, "--raw", $Raw, "--out", $Out,
          "--pattern", $Pattern, "--ext", $Ext, "--name-bracket", $NameBracket)
if ($Limit -gt 0) { $args += @("--limit", $Limit) }
& $exe @args
exit $LASTEXITCODE
