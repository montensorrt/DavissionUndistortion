using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using OpenCvSharp;
using Undistortion.Contracts;
using Undistortion.Inference;
using Undistortion.Pipe.Verify;

namespace Undistortion.Pipe;

/// <summary>去畸变管道：表构建、单图调试、冻结配方批量测试、临时目录与报告。</summary>
public sealed class UndistortionPipe : IDisposable
{
    private static readonly HashSet<string> ImageExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".bmp", ".png", ".tif", ".tiff" };

    private static readonly JsonSerializerOptions ReportJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly UndistortionPipeOptions _options;
    private readonly UndistortionRunResources _resources;
    private readonly bool _ownsResources;
    private bool _disposed;

    /// <param name="options">管道选项。</param>
    /// <param name="resources">可选共享运行资源；缺省新建并由本管道拥有。宿主/多页面应注入同一实例以实现实例与资产缓存复用。</param>
    public UndistortionPipe(UndistortionPipeOptions options, UndistortionRunResources? resources = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _resources = resources ?? new UndistortionRunResources();
        _ownsResources = resources is null;
    }

    /// <summary>本次管道使用的共享运行资源（常驻 TRT 实例 + 紧凑表资产缓存）。</summary>
    public UndistortionRunResources Resources => _resources;

    public string TempRoot => UndistortionTemp.ResolveRoot(_options.TempRoot);

    // ------------------------------------------------------------------
    // 构建表与配方草稿（不写盘、不初始化 TRT）
    // ------------------------------------------------------------------
    public Task<UndistortionTableBuildResult> BuildTableAsync(
        string matrixDirectory, int width, int height,
        Action<string>? log = null, CancellationToken token = default)
    {
        return Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            UndistortionTableBuildResult result =
                UndistortionTableBuilder.BuildFromDirectory(matrixDirectory, width, height);
            SafeLog(log, $"[table] {width}x{height}, {result.TableBytes / 1048576.0:F1} MiB, sha={(result.Sha256Hex.Length > 12 ? result.Sha256Hex[..12] : result.Sha256Hex)}，构建 {sw.ElapsedMilliseconds} ms");
            return result;
        });
    }

    public async Task<UndistortionRecipe> BuildRecipeFromMatrixDirectoryAsync(
        string matrixDirectory, int width, int height,
        Action<string>? log = null, CancellationToken token = default)
    {
        UndistortionTableBuildResult built =
            await BuildTableAsync(matrixDirectory, width, height, log, token).ConfigureAwait(false);
        var recipe = new UndistortionRecipe
        {
            Meta = new UndistortionMeta { ToolVersion = "v2" },
            Calibration = new UndistortionCalibrationSection
            {
                Width = built.Width,
                Height = built.Height,
                TableVariant = built.Header.TableVariant,
                Channels = built.Header.Channels,
                ValidPixels = built.Header.ValidPixels,
                OutOfBoundsPixels = built.Header.OutOfBoundsPixels,
                TableBytes = built.TableBytes,
                TableSha256 = built.Sha256Hex,
                TablePack = built.Pack,
            },
            Run = new UndistortionRunSection { DeviceId = 0 },
        };
        UndistortionValidationResult validation = _resources.ValidateRecipe(recipe, log);
        if (!validation.Ok) throw new InvalidOperationException(validation.ToMessage("构建出的配方无效"));
        return recipe;
    }

    // ------------------------------------------------------------------
    // 预检
    // ------------------------------------------------------------------
    public UndistortionPreflightResult PrecheckSingle(UndistortionRecipe recipe, UndistortionDebugJob job)
    {
        var issues = new List<string>();
        AddRecipeIssues(recipe, issues);
        if (issues.Count > 0) return new UndistortionPreflightResult(false, issues);
        if (string.IsNullOrWhiteSpace(job.ImagePath) || !File.Exists(job.ImagePath))
        {
            issues.Add("输入图像不存在");
            return new UndistortionPreflightResult(false, issues);
        }
        if (!IsSupportedImage(job.ImagePath))
            issues.Add("输入图像格式不支持（仅支持 bmp/png/tif/tiff）");
        if (!string.IsNullOrWhiteSpace(job.SaveResultPath) && !IsSupportedImage(job.SaveResultPath))
            issues.Add("另存结果格式不支持（仅支持 bmp/png/tif/tiff）");
        try
        {
            using Mat probe = Cv2.ImRead(job.ImagePath, ImreadModes.Grayscale);
            if (probe.Empty()) issues.Add("输入图像读取失败");
            else if (probe.Width != recipe.Calibration.Width || probe.Height != recipe.Calibration.Height)
                issues.Add($"图像尺寸 {probe.Width}x{probe.Height} 与配方 {recipe.Calibration.Width}x{recipe.Calibration.Height} 不一致");
        }
        catch (Exception ex)
        {
            issues.Add("输入图像校验失败: " + ex.Message);
        }
        return new UndistortionPreflightResult(issues.Count == 0, issues, 1);
    }

    public UndistortionPreflightResult PrecheckBatch(UndistortionRecipe recipe, UndistortionBatchJob job)
    {
        var issues = new List<string>();
        AddRecipeIssues(recipe, issues);
        string? imagesRoot = NormalizeDirectory(job.ImagesRoot, "图像根目录", issues);
        string? outputRoot = NormalizeDirectory(job.OutputRoot, "输出目录", issues);
        string? referenceRoot = string.IsNullOrWhiteSpace(job.ReferenceRoot)
            ? null
            : NormalizeDirectory(job.ReferenceRoot, "参考目录", issues);

        List<BatchItem> items = [];
        if (imagesRoot is not null)
        {
            if (!Directory.Exists(imagesRoot)) issues.Add($"图像根目录不存在: {imagesRoot}");
            else if (File.Exists(outputRoot)) issues.Add("输出路径是文件而不是目录");
            else
            {
                try { items = EnumerateImages(imagesRoot); }
                catch (Exception ex) { issues.Add("扫描图像失败: " + ex.Message); }
                if (items.Count == 0) issues.Add("图像根目录下没有支持的图像（bmp/png/tif/tiff）");
            }
        }
        if (referenceRoot is not null && !Directory.Exists(referenceRoot))
            issues.Add($"参考目录不存在: {referenceRoot}");
        if (imagesRoot is not null && outputRoot is not null && Overlaps(imagesRoot, outputRoot))
            issues.Add("输出目录不能与图像根目录重叠");
        if (referenceRoot is not null && imagesRoot is not null && Overlaps(referenceRoot, imagesRoot))
            issues.Add("参考目录不能与图像根目录重叠");
        if (referenceRoot is not null && outputRoot is not null && Overlaps(referenceRoot, outputRoot))
            issues.Add("参考目录不能与输出目录重叠");

        int missing = 0;
        if (referenceRoot is not null)
        {
            foreach (BatchItem item in items)
            {
                if (!File.Exists(Path.Combine(referenceRoot, item.RelativePath))) missing++;
            }
        }
        return new UndistortionPreflightResult(issues.Count == 0, issues, items.Count, missing);
    }

    // ------------------------------------------------------------------
    // 单图调试
    // ------------------------------------------------------------------
    public Task<UndistortionDebugResult> RunSingleAsync(
        UndistortionRecipe recipe, UndistortionDebugJob job,
        IProgress<UndistortionProgress>? progress = null,
        Action<string>? log = null, CancellationToken token = default)
    {
        return Task.Run(() => RunSingleCore(recipe, job, progress, log, token));
    }

    private UndistortionDebugResult RunSingleCore(
        UndistortionRecipe recipe, UndistortionDebugJob job,
        IProgress<UndistortionProgress>? progress, Action<string>? log, CancellationToken token)
    {
        Mat? source = null;
        Mat? output = null;
        UndistortionTempRun? temp = null;
        try
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UndistortionPipe));
            token.ThrowIfCancellationRequested();
            UndistortionValidationResult validation = _resources.ValidateRecipe(recipe, log);
            if (!validation.Ok) throw new InvalidOperationException(validation.ToMessage("配方未就绪"));
            bool tableAssetCacheHit = _resources.LastTableAssetCacheHit;
            if (string.IsNullOrWhiteSpace(job.ImagePath)) throw new ArgumentException("输入图像为空");
            if (!IsSupportedImage(job.ImagePath)) throw new ArgumentException("输入图像格式不支持（仅支持 bmp/png/tif/tiff）");

            temp = new UndistortionTempRun(TempRoot, "debug", recipe.Calibration.TableSha256,
                job.ImagePath, job.RecipeFileSha256, job.RecipePath);
            temp.Log("debug start");
            progress?.Report(new UndistortionProgress("读取图像", 0, 1));

            source = Cv2.ImRead(job.ImagePath, ImreadModes.Grayscale);
            if (source.Empty()) throw new InvalidOperationException("输入图像读取失败");
            if (source.Width != recipe.Calibration.Width || source.Height != recipe.Calibration.Height)
                throw new InvalidOperationException($"图像尺寸 {source.Width}x{source.Height} 与配方 {recipe.Calibration.Width}x{recipe.Calibration.Height} 不一致");

            UndistortionTableAsset asset = _resources.GetTableAsset(recipe, log);
            tableAssetCacheHit = _resources.LastTableAssetCacheHit;
            UndistortionConfig config = UndistortionAdapters.BuildConfig(asset, recipe.Run.DeviceId);
            progress?.Report(new UndistortionProgress("初始化引擎", 0, 1));
            UndistortionTiming timing;
            UndistortionInfo info;
            bool engineReused;
            using (IDisposable lease = _resources.Acquire())
            {
                Undistorter engine = _resources.EnsureEngine(asset, config, log);
                engineReused = _resources.LastEngineReused;
                progress?.Report(new UndistortionProgress("处理图像", 0, 1));
                output = engine.Process(source);
                timing = engine.LastTiming;
                info = engine.Info;
            }

            string debugTemp = Path.Combine(temp.Directory, "debug", Path.GetFileNameWithoutExtension(job.ImagePath) + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(debugTemp)!);
            if (!Cv2.ImWrite(debugTemp, output))
                throw new InvalidOperationException("临时结果写盘失败: " + debugTemp);
            if (!string.IsNullOrWhiteSpace(job.SaveResultPath))
            {
                if (!IsSupportedImage(job.SaveResultPath)) throw new ArgumentException("另存结果格式不支持");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(job.SaveResultPath))!);
                if (!Cv2.ImWrite(job.SaveResultPath, output))
                    throw new InvalidOperationException("另存结果写盘失败: " + job.SaveResultPath);
            }

            temp.Log($"ok h2d={timing.H2dMs:F3} infer={timing.InferMs:F3} d2h={timing.D2hMs:F3} total={timing.TotalMs:F3} ms");
            temp.Complete(true, null, log);
            progress?.Report(new UndistortionProgress("完成", 1, 1));
            SafeLog(log, $"[debug] 完成: {Path.GetFileName(job.ImagePath)}，total={timing.TotalMs:F3} ms");
            var success = new UndistortionDebugResult
            {
                Ok = true,
                Message = "处理完成",
                Width = source.Width,
                Height = source.Height,
                Timing = timing,
                Info = info,
                Source = source,
                Output = output,
                TempDirectory = null,
                EngineReused = engineReused,
                TableAssetCacheHit = tableAssetCacheHit,
            };
            source = null;
            output = null;
            return success;
        }
        catch (Exception ex)
        {
            string message = ex is OperationCanceledException ? "已取消" : ex.Message;
            temp?.Log("failed: " + ex);
            temp?.Complete(false, message, log);
            source?.Dispose();
            output?.Dispose();
            SafeLog(log, "[debug] 失败: " + message);
            return new UndistortionDebugResult
            {
                Ok = false,
                Message = message,
                TempDirectory = temp?.Directory,
            };
        }
    }

    // ------------------------------------------------------------------
    // 批量测试
    // ------------------------------------------------------------------
    public Task<UndistortionBatchReport> RunBatchAsync(
        UndistortionRecipe frozenRecipe, UndistortionBatchJob job,
        IProgress<UndistortionProgress>? progress = null,
        Action<string>? log = null, CancellationToken token = default)
    {
        return Task.Run(() => RunBatchCore(frozenRecipe, job, progress, log, token));
    }

    private UndistortionBatchReport RunBatchCore(
        UndistortionRecipe frozenRecipe, UndistortionBatchJob job,
        IProgress<UndistortionProgress>? progress, Action<string>? log, CancellationToken token)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(UndistortionPipe));
        UndistortionPreflightResult pre = PrecheckBatch(frozenRecipe, job);
        if (!pre.Ok)
            throw new InvalidOperationException(pre.Issues.Count == 0 ? "批量预检失败" : string.Join("\n", pre.Issues));
        if (pre.ReferenceMissing > 0)
            SafeLog(log, $"[batch] 参考目录缺少 {pre.ReferenceMissing} 张图，相关图像将记为参考失败");

        string imagesRoot = NormalizeDirectory(job.ImagesRoot)!;
        string outputRoot = NormalizeDirectory(job.OutputRoot)!;
        string? referenceRoot = string.IsNullOrWhiteSpace(job.ReferenceRoot)
            ? null
            : NormalizeDirectory(job.ReferenceRoot);
        List<BatchItem> items = EnumerateImages(imagesRoot);
        DateTime started = DateTime.Now;
        var temp = new UndistortionTempRun(TempRoot, "batch", frozenRecipe.Calibration.TableSha256,
            imagesRoot, job.RecipeFileSha256, job.RecipePath);
        var rows = new List<UndistortionBatchRow>();
        var summary = new UndistortionBatchSummary
        {
            Total = items.Count,
            StartedAt = started.ToString("yyyy-MM-dd HH:mm:ss"),
        };
        bool cancelled = false;
        int processingFailed = 0;
        int referenceMissing = 0;
        int imagesCompared = 0;
        long pixelTotal = 0;
        long diffPixelsTotal = 0;
        long countGe2Total = 0;
        int maxAbsDiff = 0;
        double psnrMin = double.PositiveInfinity;
        bool hasPsnr = false;
        bool allProcessedOk = true;
        bool allReferenceComplete = true;
        bool allExact = true;

        try
        {
            Directory.CreateDirectory(outputRoot);
            // 同一共享资源上的批量运行整体串行：既复用常驻 TRT/表资产，也防止中途被其它页面重建引擎。
            using IDisposable resourceLease = _resources.Acquire();
            UndistortionValidationResult validation = _resources.ValidateRecipe(frozenRecipe, log);
            if (!validation.Ok) throw new InvalidOperationException(validation.ToMessage("配方未就绪"));
            UndistortionTableAsset asset = _resources.GetTableAsset(frozenRecipe, log);
            bool tableAssetCacheHit = _resources.LastTableAssetCacheHit;
            UndistortionConfig config = UndistortionAdapters.BuildConfig(asset, frozenRecipe.Run.DeviceId);
            Undistorter engine = _resources.EnsureEngine(asset, config, log);
            bool engineReusedAtFirstImage = _resources.LastEngineReused;
            SafeLog(log, "[batch] 引擎就绪: " + engine.Info);
            temp.Log("engine ready: " + engine.Info);
            using var dst = new Mat(config.Height, config.Width, MatType.CV_8UC1);
            for (int i = 0; i < items.Count; i++)
            {
                if (token.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }
                BatchItem item = items[i];
                var row = new UndistortionBatchRow
                {
                    RelativePath = item.RelativePath,
                    OutputRelativePath = item.RelativePath,
                };
                try
                {
                    using Mat src = Cv2.ImRead(item.FullPath, ImreadModes.Grayscale);
                    if (src.Empty()) throw new InvalidOperationException("输入图像读取失败");
                    if (src.Width != config.Width || src.Height != config.Height)
                        throw new InvalidOperationException($"图像尺寸 {src.Width}x{src.Height} 与配方 {config.Width}x{config.Height} 不一致");
                    engine.Process(src, dst);
                    row.Width = config.Width;
                    row.Height = config.Height;
                    row.H2dMs = engine.LastTiming.H2dMs;
                    row.InferMs = engine.LastTiming.InferMs;
                    row.D2hMs = engine.LastTiming.D2hMs;
                    row.TotalMs = engine.LastTiming.TotalMs;

                    string outPath = Path.Combine(outputRoot, item.RelativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                    if (!Cv2.ImWrite(outPath, dst))
                        throw new InvalidOperationException("结果图写盘失败: " + outPath);

                    if (referenceRoot is not null)
                    {
                        row.ReferenceRelativePath = item.RelativePath;
                        string refPath = Path.Combine(referenceRoot, item.RelativePath);
                        if (!File.Exists(refPath))
                        {
                            row.ReferenceMissing = true;
                            referenceMissing++;
                            allReferenceComplete = false;
                        }
                        else
                        {
                            try
                            {
                                using Mat reference = Cv2.ImRead(refPath, ImreadModes.Grayscale);
                                if (reference.Empty()) throw new InvalidOperationException("参考图读取失败");
                                if (reference.Width != config.Width || reference.Height != config.Height)
                                    throw new InvalidOperationException($"参考图尺寸 {reference.Width}x{reference.Height} 与配方不一致");
                                ImageDiff diff = ImageComparer.Compare(dst, reference);
                                imagesCompared++;
                                row.ExactMatch = diff.ExactMatch;
                                row.DiffPixels = diff.DiffPixels;
                                row.MaxAbsDiff = diff.MaxAbsDiff;
                                row.CountGe2 = diff.CountGe2;
                                row.Mae = diff.Mae;
                                row.PsnrDb = diff.PsnrDb;
                                allExact &= diff.ExactMatch;
                                pixelTotal += (long)config.Width * config.Height;
                                diffPixelsTotal += diff.DiffPixels;
                                maxAbsDiff = Math.Max(maxAbsDiff, diff.MaxAbsDiff);
                                countGe2Total += diff.CountGe2;
                                if (diff.PsnrDb.HasValue)
                                {
                                    psnrMin = Math.Min(psnrMin, diff.PsnrDb.Value);
                                    hasPsnr = true;
                                }
                            }
                            catch (Exception ex)
                            {
                                row.ReferenceError = ex.Message;
                                allReferenceComplete = false;
                                SafeLog(log, $"[batch] 参考失败 {item.RelativePath}: {ex.Message}");
                            }
                        }
                    }
                    row.Ok = true;
                    SafeLog(log, row.ReferenceRelativePath is null
                        ? $"[batch] {item.RelativePath} total={row.TotalMs:F3} ms"
                        : $"[batch] {item.RelativePath} diff={row.DiffPixels} max={row.MaxAbsDiff} ge2={row.CountGe2} total={row.TotalMs:F3} ms");
                }
                catch (Exception ex)
                {
                    row.Ok = false;
                    row.Error = ex.Message;
                    processingFailed++;
                    allProcessedOk = false;
                    allExact = false;
                    SafeLog(log, $"[batch] 失败 {item.RelativePath}: {ex.Message}");
                    temp.Log("row failed: " + item.RelativePath + " | " + ex.Message);
                }

                rows.Add(row);
                summary.Processed = rows.Count;
                summary.ProcessingFailed = processingFailed;
                progress?.Report(new UndistortionProgress("批量处理", rows.Count, items.Count));
                temp.Log($"progress {rows.Count}/{items.Count}: {item.RelativePath} ok={row.Ok}");
            }

            int referenceCount = rows.Count(x => x.ReferenceRelativePath is not null);
            UndistortionBatchVerifySummary? verifySummary = null;
            bool? overall = null;
            if (referenceRoot is not null)
            {
                double diffRatio = pixelTotal > 0 ? (double)diffPixelsTotal / pixelTotal : 1.0;
                bool psnrOk = !hasPsnr || psnrMin >= 60.0;
                bool legacyPassed = allProcessedOk && allReferenceComplete && !cancelled &&
                                    maxAbsDiff <= 1 && diffRatio <= 1e-5 && countGe2Total == 0 && psnrOk;
                bool strictPassed = allProcessedOk && allReferenceComplete && !cancelled &&
                                    referenceCount > 0 && allExact;
                bool passed = job.Profile == VerifyProfile.Strict ? strictPassed : legacyPassed;
                verifySummary = new UndistortionBatchVerifySummary
                {
                    Enabled = true,
                    Profile = job.Profile.ToString(),
                    Passed = passed,
                    ImagesCompared = imagesCompared,
                    ReferenceMissing = referenceMissing + rows.Count(x => x.ReferenceError is not null),
                    PixelTotal = pixelTotal,
                    DiffPixels = diffPixelsTotal,
                    DiffRatio = diffRatio,
                    MaxAbsDiff = maxAbsDiff,
                    CountGe2 = countGe2Total,
                    PsnrMinDb = hasPsnr ? psnrMin : null,
                };
                overall = passed;
            }
            summary.Processed = rows.Count;
            summary.ProcessingFailed = processingFailed;
            summary.Cancelled = cancelled;
            summary.MeanTotalMs = rows.Where(x => x.Ok).Select(x => x.TotalMs).DefaultIfEmpty(0).Average();
            summary.Verify = verifySummary;
            summary.OverallPassed = overall;
            summary.FinishedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            var report = new UndistortionBatchReport
            {
                RecipePath = job.RecipePath ?? "",
                RecipeFileSha256 = job.RecipeFileSha256 ?? "",
                TableSha256 = frozenRecipe.Calibration.TableSha256,
                Width = frozenRecipe.Calibration.Width,
                Height = frozenRecipe.Calibration.Height,
                DeviceId = frozenRecipe.Run.DeviceId,
                ImagesRoot = imagesRoot,
                OutputRoot = outputRoot,
                ReferenceRoot = referenceRoot,
                VerifyProfile = referenceRoot is null ? "" : job.Profile.ToString(),
                Gpu = engine.Info.GpuName,
                TensorRtVersion = engine.Info.TensorRtVersion,
                StartedAt = summary.StartedAt,
                FinishedAt = summary.FinishedAt,
                Summary = summary,
                Images = rows,
                JsonPath = Path.Combine(outputRoot, "batch_report.json"),
                CsvPath = Path.Combine(outputRoot, "batch_report.csv"),
                EngineReusedAtFirstImage = engineReusedAtFirstImage,
                EngineCreateCount = _resources.EngineCreateCount,
                EngineReuseCount = _resources.EngineReuseCount,
                TableAssetCacheHit = tableAssetCacheHit,
                TableAssetHitCount = _resources.TableAssetHitCount,
                TableAssetMissCount = _resources.TableAssetMissCount,
            };
            WriteReports(report);
            bool success = !cancelled && processingFailed == 0;
            temp.Complete(success, cancelled ? "cancelled" : null, log);
            report.TempDirectory = success ? null : temp.Directory;
            progress?.Report(new UndistortionProgress(success ? "完成" : "有失败行", rows.Count, items.Count));
            return report;
        }
        catch (Exception ex)
        {
            temp.Log("batch fatal: " + ex);
            temp.Complete(false, ex.Message, log);
            SafeLog(log, "[batch] 批量执行失败: " + ex.Message);
            throw new InvalidOperationException($"批量执行失败: {ex.Message}；临时目录: {temp.Directory}", ex);
        }
    }

    // ------------------------------------------------------------------
    // 临时目录
    // ------------------------------------------------------------------
    public int CleanupExpiredTemp(Action<string>? log = null) =>
        UndistortionTemp.CleanupExpired(_options.TempRoot, _options.TempRetentionDays, log);

    public int ClearTempRuns(Action<string>? log = null) =>
        UndistortionTemp.ClearRuns(_options.TempRoot, log);

    // ------------------------------------------------------------------
    // 内部
    // ------------------------------------------------------------------
    private void AddRecipeIssues(UndistortionRecipe recipe, List<string> issues)
    {
        if (recipe is null)
        {
            issues.Add("配方为空");
            return;
        }
        UndistortionValidationResult v = _resources.ValidateRecipe(recipe);
        if (!v.Ok) issues.AddRange(v.Issues);
    }

    private static string? NormalizeDirectory(string path, string name, List<string> issues)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            issues.Add(name + "不能为空");
            return null;
        }
        try { return Path.GetFullPath(path); }
        catch (Exception ex)
        {
            issues.Add($"{name}路径非法: {ex.Message}");
            return null;
        }
    }

    private static string? NormalizeDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        return Path.GetFullPath(path);
    }

    private static string NormalizeForCompare(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool Overlaps(string a, string b)
    {
        string pa = NormalizeForCompare(a);
        string pb = NormalizeForCompare(b);
        return IsSameOrUnder(pa, pb) || IsSameOrUnder(pb, pa);
    }

    private static bool IsSameOrUnder(string child, string parent)
    {
        if (string.Equals(child, parent, StringComparison.OrdinalIgnoreCase)) return true;
        return child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static List<BatchItem> EnumerateImages(string root)
    {
        var result = new List<BatchItem>();
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (!ImageExtensions.Contains(Path.GetExtension(file))) continue;
            string rel = Path.GetRelativePath(root, file);
            result.Add(new BatchItem(Path.GetFullPath(file), rel));
        }
        result.Sort((x, y) => StringComparer.Ordinal.Compare(x.RelativePath, y.RelativePath));
        return result;
    }

    private static bool IsSupportedImage(string path) =>
        ImageExtensions.Contains(Path.GetExtension(path));

    private static void WriteReports(UndistortionBatchReport report)
    {
        File.WriteAllText(report.JsonPath, JsonSerializer.Serialize(report, ReportJson), new UTF8Encoding(false));
        var sb = new StringBuilder();
        sb.AppendLine("relativePath,outputRelativePath,ok,error,width,height,timingH2dMs,timingInferMs,timingD2hMs,timingTotalMs,exactMatch,diffPixels,maxAbsDiff,countGe2,mae,psnrDb,referenceRelativePath,referenceMissing,referenceError");
        foreach (UndistortionBatchRow r in report.Images)
        {
            sb.AppendLine(string.Join(",",
                Csv(r.RelativePath), Csv(r.OutputRelativePath), Csv(r.Ok ? "true" : "false"), Csv(r.Error),
                r.Width.ToString(CultureInfo.InvariantCulture), r.Height.ToString(CultureInfo.InvariantCulture),
                F(r.H2dMs), F(r.InferMs), F(r.D2hMs), F(r.TotalMs),
                Csv(r.ExactMatch ? "true" : "false"), r.DiffPixels.ToString(CultureInfo.InvariantCulture),
                r.MaxAbsDiff.ToString(CultureInfo.InvariantCulture), r.CountGe2.ToString(CultureInfo.InvariantCulture),
                F(r.Mae), Csv(r.PsnrDb is null ? "" : r.PsnrDb.Value.ToString("0.###", CultureInfo.InvariantCulture)),
                Csv(r.ReferenceRelativePath), Csv(r.ReferenceMissing ? "true" : "false"), Csv(r.ReferenceError)));
        }
        File.WriteAllText(report.CsvPath, sb.ToString(), new UTF8Encoding(false));
    }

    private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (!value.Contains(',') && !value.Contains('"') && !value.Contains('\n') && !value.Contains('\r')) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static void SafeLog(Action<string>? log, string message)
    {
        try { log?.Invoke(message); } catch { /* 日志回调不能影响算法链路 */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // 共享资源由宿主统一释放；只有本管道自建的资源才在这里释放。
        if (_ownsResources) _resources.Dispose();
    }

    private sealed record BatchItem(string FullPath, string RelativePath);
}
