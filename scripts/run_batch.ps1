# ===================================================================
# 批量去畸变（递归 + 保持目录结构 + 中括号改名）
#
#   powershell -ExecutionPolicy Bypass -File scripts\run_batch.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\run_batch.ps1 `
#       -Raw  dataset\davisson\cpu16\pic_cpo16\ee3\30-1\raw `
#       -Out  dataset\davisson\cpu16\pic_cpo16\ee3\30-1\undistorted
#   # 断点续跑（已存在的输出跳过）
#   powershell -ExecutionPolicy Bypass -File scripts\run_batch.ps1 -SkipExisting
#
# 规则：raw\<相对目录>\Davisson[...][...][...][APD2644021_A1_PIC_1_1][时间].bmp
#    →  out\<相对目录>\APD2644021_A1_PIC_1_1.png
# 默认输出后缀 .png（无损）；要 BMP 就 -Ext .bmp。
# 离线参数（矩阵目录 / 数据目录）全部来自本脚本，代码里没有配置文件。
# ===================================================================
param(
    [string]$Raw = "",
    [string]$Out = "",
    [string]$Matrix = "",
    [string]$Pattern = "*.bmp",
    [string]$Ext = ".png",
    [int]$NameBracket = 4,
    [int]$Limit = 0,
    [string]$Json = "",
    [switch]$SkipExisting,
    [switch]$NoRecursive
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$workspace = Split-Path -Parent $root
$v0 = Join-Path $workspace "undistortion_standaloneV0"

if ([string]::IsNullOrWhiteSpace($Raw)) { $Raw = Join-Path $v0 "demo\raw" }
if ([string]::IsNullOrWhiteSpace($Out)) { $Out = Join-Path $v0 "demo\undistorted" }
if ([string]::IsNullOrWhiteSpace($Matrix)) { $Matrix = Join-Path $v0 "botong25" }

if (-not (Test-Path $Raw)) { throw "raw 目录不存在: $Raw" }
if (-not (Test-Path $Matrix)) { throw "矩阵目录不存在: $Matrix" }

dotnet build (Join-Path $root "csharp\Undistortion.sln") -c Release --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "C# 构建失败" }

. (Join-Path $PSScriptRoot "_env.ps1")

$exe = Join-Path $root "csharp\Undistortion.Tools\bin\Release\net8.0\Undistortion.Tools.exe"
$argv = @(
    "batch",
    "--raw", $Raw,
    "--out", $Out,
    "--matrix", $Matrix,
    "--pattern", $Pattern,
    "--ext", $Ext,
    "--name-bracket", $NameBracket,
    "--limit", $Limit
)
if ($Json -ne "") { $argv += @("--json", $Json) }
if ($SkipExisting) { $argv += "--skip-existing" }
if ($NoRecursive) { $argv += "--no-recursive" }

& $exe @argv
exit $LASTEXITCODE
