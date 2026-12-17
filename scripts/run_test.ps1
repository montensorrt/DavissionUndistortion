# 最小单图测试：加载配方 → 初始化引擎 → 去畸变 → 保存结果
#   powershell -ExecutionPolicy Bypass -File scripts\run_test.ps1
param(
    [string]$Image = "",
    [string]$Recipe = "",
    [string]$Out = "",
    [string]$Temp = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$workspace = Split-Path -Parent (Split-Path -Parent $root)
$v0 = Join-Path $workspace "Algorithms\undistortion_standaloneV0"

if ([string]::IsNullOrWhiteSpace($Image)) { $Image = Join-Path $v0 "demo\raw\PIC_1_1.bmp" }
if ([string]::IsNullOrWhiteSpace($Recipe)) { $Recipe = Join-Path $root "data\recipes\botong25_5120x4096.bin" }
if ([string]::IsNullOrWhiteSpace($Out)) { $Out = Join-Path $root "data\tmp\run_test\result.bmp" }
if ([string]::IsNullOrWhiteSpace($Temp)) { $Temp = Join-Path $root "data\tmp" }

foreach ($p in @($Image, $Recipe)) {
    if (-not (Test-Path $p)) { throw "输入不存在: $p" }
}
New-Item -ItemType Directory -Force (Split-Path -Parent $Out) | Out-Null

dotnet build (Join-Path $root "csharp\Undistortion.sln") -c Release --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "C# 构建失败" }
. (Join-Path $PSScriptRoot "_env.ps1")

$exe = Join-Path $root "csharp\Undistortion.Test\bin\Release\net8.0\Undistortion.Test.exe"
& $exe run --recipe $Recipe --image $Image --out $Out --temp $Temp
exit $LASTEXITCODE
