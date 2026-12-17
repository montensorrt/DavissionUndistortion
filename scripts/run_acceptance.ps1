# UndistortionV2 可复现算法验收
#   1) 构建 native + C#
#   2) 用同机重新生成的 V1 TRT 结果作为严格基线
#   3) V2 紧凑表对 V1 TRT 严格 0 差异
#   4) V2 对 V1 CPU 使用历史容差档
#   5) UDR2 契约 + GUI headless/window smoke
# 所有运行期产物位于 data\tmp\acceptance；报告证据复制到 document\data。
param(
    [string]$Recipe = "",
    [string]$Temp = "",
    [switch]$SkipNativeBuild,
    [switch]$SkipWindowSmoke
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$workspace = Split-Path -Parent (Split-Path -Parent $root)
$v1Root = Join-Path $workspace "Algorithms\undistortion"
$v0 = Join-Path $workspace "Algorithms\undistortion_standaloneV0"
$matrix = Join-Path $v0 "botong25"
$raw = Join-Path $v0 "demo\raw"
$cpuRef = Join-Path $v0 "demo\output0"

if ([string]::IsNullOrWhiteSpace($Recipe)) { $Recipe = Join-Path $root "data\recipes\botong25_5120x4096.bin" }
if ([string]::IsNullOrWhiteSpace($Temp)) { $Temp = Join-Path $root "data\tmp\acceptance" }
New-Item -ItemType Directory -Force $Temp | Out-Null

. (Join-Path $PSScriptRoot "_env.ps1")

if (-not $SkipNativeBuild) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "build_native.ps1")
    if ($LASTEXITCODE -ne 0) { throw "native 构建失败" }
}

dotnet build (Join-Path $root "csharp\Undistortion.sln") -c Release --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "V2 C# 构建失败" }

$test = Join-Path $root "csharp\Undistortion.Test\bin\Release\net8.0\Undistortion.Test.exe"
$tools = Join-Path $root "csharp\Undistortion.Tools\bin\Release\net8.0\Undistortion.Tools.exe"
$app = Join-Path $root "csharp\Undistortion.GUI.App\bin\Release\net8.0-windows\Undistortion.GUI.App.exe"

if (-not (Test-Path $Recipe)) {
    & $test recipe --matrix $matrix --width 5120 --height 4096 --device 0 --out $Recipe --temp $Temp
    if ($LASTEXITCODE -ne 0) { throw "生成初始配方失败" }
}

# V1 基线工具：不存在则构建 V1
$v1Tools = Join-Path $v1Root "csharp\Undistortion.Tools\bin\Release\net8.0\Undistortion.Tools.exe"
if (-not (Test-Path $v1Tools)) {
    dotnet build (Join-Path $v1Root "csharp\Undistortion.sln") -c Release --nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "V1 构建失败" }
}

$v1Out = Join-Path $Temp "v1-trt"
$v1Json = Join-Path $Temp "v1-trt-report.json"
$strictOut = Join-Path $Temp "v2-strict"
$legacyOut = Join-Path $Temp "v2-legacy"

Write-Host "[1/7] 生成同机 V1 TRT 40 图基线..." -ForegroundColor Cyan
& $v1Tools verify --raw $raw --matrix $matrix --out $v1Out --json $v1Json
if ($LASTEXITCODE -ne 0) { throw "V1 TRT 基线生成失败" }

Write-Host "[2/7] V2 严格档 vs V1 TRT..." -ForegroundColor Cyan
& $test verify --recipe $Recipe --raw $raw --ref $v1Out --out $strictOut --profile strict --temp $Temp
if ($LASTEXITCODE -ne 0) { throw "V2 严格档未通过" }

Write-Host "[3/7] V2 历史容差档 vs V1 CPU..." -ForegroundColor Cyan
& $test verify --recipe $Recipe --raw $raw --ref $cpuRef --out $legacyOut --profile legacy --temp $Temp
if ($LASTEXITCODE -ne 0) { throw "V2 历史容差档未通过" }

Write-Host "[4/7] UDR2 契约..." -ForegroundColor Cyan
& $test contract --matrix $matrix --width 5120 --height 4096 --out (Join-Path $Temp "contract-recipe.bin") --temp $Temp
if ($LASTEXITCODE -ne 0) { throw "UDR2 契约失败" }

Write-Host "[5/7] 共享实例/表资产缓存（批量第一张图复用）..." -ForegroundColor Cyan
$reuseRaw = Join-Path $Temp "reuse-raw"
New-Item -ItemType Directory -Force $reuseRaw | Out-Null
Copy-Item (Join-Path $raw "PIC_1_1.bmp") (Join-Path $reuseRaw "PIC_1_1.bmp") -Force
Copy-Item (Join-Path $raw "PIC_1_2.bmp") (Join-Path $reuseRaw "PIC_1_2.bmp") -Force
$reuseOut = Join-Path $Temp "reuse-out"
$reuseJson = Join-Path $Temp "reuse-summary.json"
& $test reuse --recipe $Recipe --image (Join-Path $raw "PIC_1_1.bmp") --raw $reuseRaw --out $reuseOut `
               --json $reuseJson --temp (Join-Path $Temp "reuse-temp")
if ($LASTEXITCODE -ne 0) { throw "共享实例复用测试失败" }

Write-Host "[6/7] GUI headless smoke..." -ForegroundColor Cyan
$smokeMarker = Join-Path (Split-Path $app) "smoke-result.txt"
Remove-Item $smokeMarker -ErrorAction SilentlyContinue
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $app
$psi.Arguments = "--smoke-headless"
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$p = [System.Diagnostics.Process]::Start($psi)
if (-not $p.WaitForExit(60000)) { Stop-Process -Id $p.Id -Force; throw "GUI headless smoke 超时" }
if ($p.ExitCode -ne 0 -or -not (Test-Path $smokeMarker) -or -not ((Get-Content $smokeMarker -Raw -Encoding UTF8).StartsWith("ok"))) {
    throw "GUI headless smoke 失败"
}

Remove-Item $smokeMarker -ErrorAction SilentlyContinue
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $app
$psi.Arguments = "--smoke-state"
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$p = [System.Diagnostics.Process]::Start($psi)
if (-not $p.WaitForExit(60000)) { Stop-Process -Id $p.Id -Force; throw "GUI state smoke 超时" }
if ($p.ExitCode -ne 0 -or -not (Test-Path $smokeMarker) -or -not ((Get-Content $smokeMarker -Raw -Encoding UTF8).StartsWith("state-ok"))) {
    throw "GUI state smoke 失败（UI 状态回填/保存）"
}
$stateSmokeText = Get-Content $smokeMarker -Raw -Encoding UTF8

if (-not $SkipWindowSmoke) {
    Remove-Item $smokeMarker -ErrorAction SilentlyContinue
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $app
    $psi.Arguments = "--smoke --smoke-recipe `"$Recipe`""
    $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    if (-not $p.WaitForExit(60000)) { Stop-Process -Id $p.Id -Force; throw "GUI window smoke 超时" }
    if ($p.ExitCode -ne 0 -or -not (Test-Path $smokeMarker) -or -not ((Get-Content $smokeMarker -Raw -Encoding UTF8).StartsWith("window-ok"))) {
        throw "GUI window smoke 失败"
    }
}

Write-Host "[7/7] 复制报告证据到 document\data..." -ForegroundColor Cyan
$evidence = Join-Path $root "document\data"
New-Item -ItemType Directory -Force $evidence | Out-Null
Copy-Item $v1Json (Join-Path $evidence "accept_v1_trt_report.json") -Force
Copy-Item (Join-Path $strictOut "batch_report.json") (Join-Path $evidence "accept_v2_strict_report.json") -Force
Copy-Item (Join-Path $legacyOut "batch_report.json") (Join-Path $evidence "accept_v2_cpu_legacy_report.json") -Force
Copy-Item $reuseJson (Join-Path $evidence "accept_reuse_summary.json") -Force
Copy-Item (Join-Path $reuseOut "batch_report.json") (Join-Path $evidence "accept_reuse_batch_report.json") -Force
if ($stateSmokeText) {
    Set-Content (Join-Path $evidence "accept_gui_state_smoke.txt") $stateSmokeText -Encoding UTF8
}

$strict = Get-Content (Join-Path $strictOut "batch_report.json") -Raw -Encoding UTF8 | ConvertFrom-Json
$legacy = Get-Content (Join-Path $legacyOut "batch_report.json") -Raw -Encoding UTF8 | ConvertFrom-Json
$reuse = Get-Content $reuseJson -Raw -Encoding UTF8 | ConvertFrom-Json
$summary = [ordered]@{
    date = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
    platform = "Windows x64"
    dotnet = "net8.0"
    gpu = $strict.gpu
    tensorRt = $strict.tensorRtVersion
    recipe = $strict.recipePath
    recipeFileSha256 = $strict.recipeFileSha256
    tableSha256 = $strict.tableSha256
    strict = [ordered]@{
        images = $strict.summary.total
        compared = $strict.summary.verify.imagesCompared
        passed = $strict.summary.verify.passed
        diffPixels = $strict.summary.verify.diffPixels
        pixelTotal = $strict.summary.verify.pixelTotal
        maxAbsDiff = $strict.summary.verify.maxAbsDiff
        countGe2 = $strict.summary.verify.countGe2
    }
    legacyCpu = [ordered]@{
        images = $legacy.summary.total
        compared = $legacy.summary.verify.imagesCompared
        passed = $legacy.summary.verify.passed
        diffPixels = $legacy.summary.verify.diffPixels
        diffRatio = $legacy.summary.verify.diffRatio
        maxAbsDiff = $legacy.summary.verify.maxAbsDiff
        countGe2 = $legacy.summary.verify.countGe2
        psnrMinDb = $legacy.summary.verify.psnrMinDb
    }
    guiStateSmoke = "PASS"
    sharedResources = [ordered]@{
        tableAssetMissCount = $reuse.tableAssetMissCount
        tableAssetHitCount = $reuse.tableAssetHitCount
        engineCreateCount = $reuse.engineCreateCount
        engineReuseCount = $reuse.engineReuseCount
        debugEngineReused = $reuse.debugEngineReused
        batchEngineReusedAtFirstImage = $reuse.batchEngineReusedAtFirstImage
        batchTableAssetCacheHit = $reuse.batchTableAssetCacheHit
        batchImages = $reuse.batchImages
        passed = $reuse.passed
    }
}
$summary | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $evidence "acceptance_summary.json") -Encoding UTF8

Write-Host ""
Write-Host "严格档: 差异 $($strict.summary.verify.diffPixels)/$($strict.summary.verify.pixelTotal)，max=$($strict.summary.verify.maxAbsDiff)，PASS=$($strict.summary.verify.passed)" -ForegroundColor Green
$legacyRatio = [double]$legacy.summary.verify.diffRatio
Write-Host ("历史档: 差异 {0}，ratio={1:E3}，max={2}，PSNR={3}，PASS={4}" -f $legacy.summary.verify.diffPixels, $legacyRatio, $legacy.summary.verify.maxAbsDiff, $legacy.summary.verify.psnrMinDb, $legacy.summary.verify.passed) -ForegroundColor Green
Write-Host "共享实例: 批量第一张图复用=$($reuse.batchEngineReusedAtFirstImage)，engine create=$($reuse.engineCreateCount)，reuse=$($reuse.engineReuseCount)，表资产 hit=$($reuse.tableAssetHitCount)，miss=$($reuse.tableAssetMissCount)" -ForegroundColor Green
Write-Host "[ok] 验收通过，证据位于: $evidence" -ForegroundColor Green
