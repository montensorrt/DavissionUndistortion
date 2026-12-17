# 批量验证：V2 配方 + 图像目录 + 可选参考目录
#   powershell -ExecutionPolicy Bypass -File scripts\run_verify.ps1 -Ref <目录> -Profile strict
param(
    [string]$Recipe = "",
    [string]$Raw = "",
    [string]$Ref = "",
    [string]$Out = "",
    [string]$Profile = "strict",
    [string]$Temp = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$workspace = Split-Path -Parent (Split-Path -Parent $root)
$v0 = Join-Path $workspace "Algorithms\undistortion_standaloneV0"

if ([string]::IsNullOrWhiteSpace($Recipe)) { $Recipe = Join-Path $root "data\recipes\botong25_5120x4096.bin" }
if ([string]::IsNullOrWhiteSpace($Raw)) { $Raw = Join-Path $v0 "demo\raw" }
if ([string]::IsNullOrWhiteSpace($Out)) { $Out = Join-Path $root "data\tmp\verify" }
if ([string]::IsNullOrWhiteSpace($Temp)) { $Temp = Join-Path $root "data\tmp" }

foreach ($p in @($Recipe, $Raw)) {
    if (-not (Test-Path $p)) { throw "输入不存在: $p" }
}
if ($Ref -and -not (Test-Path $Ref)) { throw "参考目录不存在: $Ref" }

dotnet build (Join-Path $root "csharp\Undistortion.sln") -c Release --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "C# 构建失败" }
. (Join-Path $PSScriptRoot "_env.ps1")

$exe = Join-Path $root "csharp\Undistortion.Tools\bin\Release\net8.0\Undistortion.Tools.exe"
$args = @("verify", "--recipe", $Recipe, "--raw", $Raw, "--out", $Out, "--profile", $Profile, "--temp", $Temp)
if ($Ref) { $args += @("--ref", $Ref) }
& $exe @args
exit $LASTEXITCODE
