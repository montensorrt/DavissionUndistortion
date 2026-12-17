using System.Text.Json.Serialization;
using OpenCvSharp;
using Undistortion.Inference;

namespace Undistortion.Pipe;

public sealed record UndistortionJobContext(UndistortionJobKind Kind, string Input);
public enum UndistortionJobKind { Debug, Batch }
public enum VerifyProfile { Strict, LegacyTolerance }

public sealed record UndistortionDebugJob(
    string ImagePath,
    string? SaveResultPath = null,
    string? RecipePath = null,
    string? RecipeFileSha256 = null);

public sealed record UndistortionBatchJob(
    string ImagesRoot,
    string OutputRoot,
    string? ReferenceRoot = null,
    VerifyProfile Profile = VerifyProfile.Strict,
    string? RecipePath = null,
    string? RecipeFileSha256 = null);

public sealed record UndistortionProgress(string Stage, int Completed, int Total);

public sealed record UndistortionPreflightResult(
    bool Ok,
    IReadOnlyList<string> Issues,
    int ImageCount = 0,
    int ReferenceMissing = 0);

public sealed class UndistortionDebugResult : IDisposable
{
    public bool Ok { get; init; }
    public string Message { get; init; } = "";
    public int Width { get; init; }
    public int Height { get; init; }
    public UndistortionTiming? Timing { get; init; }
    public UndistortionInfo? Info { get; init; }
    public bool EngineReused { get; init; }
    public bool TableAssetCacheHit { get; init; }
    public string? TempDirectory { get; init; }
    public string? TempResultPath { get; init; }
    public Mat? Source { get; init; }
    public Mat? Output { get; init; }

    public void Dispose()
    {
        Source?.Dispose();
        Output?.Dispose();
    }
}

public sealed class UndistortionBatchRow
{
    public string RelativePath { get; set; } = "";
    public string OutputRelativePath { get; set; } = "";
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double H2dMs { get; set; }
    public double InferMs { get; set; }
    public double D2hMs { get; set; }
    public double TotalMs { get; set; }
    public string? ReferenceRelativePath { get; set; }
    public bool ReferenceMissing { get; set; }
    public string? ReferenceError { get; set; }
    public bool ExactMatch { get; set; }
    public long DiffPixels { get; set; }
    public int MaxAbsDiff { get; set; }
    public long CountGe2 { get; set; }
    public double Mae { get; set; }
    public double? PsnrDb { get; set; }

    [JsonIgnore] public string StatusText => Ok ? "成功" : "失败";
    [JsonIgnore] public string ReferenceStatus => ReferenceRelativePath is null
        ? ""
        : ReferenceMissing ? "缺失" : ReferenceError is not null ? "读失败" : "已比对";
}

public sealed class UndistortionBatchVerifySummary
{
    public bool Enabled { get; set; }
    public string? Profile { get; set; }
    public bool Passed { get; set; }
    public int ImagesCompared { get; set; }
    public int ReferenceMissing { get; set; }
    public long PixelTotal { get; set; }
    public long DiffPixels { get; set; }
    public double DiffRatio { get; set; }
    public int MaxAbsDiff { get; set; }
    public long CountGe2 { get; set; }
    public double? PsnrMinDb { get; set; }
}

public sealed class UndistortionBatchSummary
{
    public int Total { get; set; }
    public int Processed { get; set; }
    public int ProcessingFailed { get; set; }
    public bool Cancelled { get; set; }
    public string StartedAt { get; set; } = "";
    public string FinishedAt { get; set; } = "";
    public double MeanTotalMs { get; set; }
    public UndistortionBatchVerifySummary? Verify { get; set; }
    public bool? OverallPassed { get; set; }
}

public sealed class UndistortionBatchReport
{
    public string RecipePath { get; set; } = "";
    public string RecipeFileSha256 { get; set; } = "";
    public string TableSha256 { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public int DeviceId { get; set; }
    public string ImagesRoot { get; set; } = "";
    public string OutputRoot { get; set; } = "";
    public string? ReferenceRoot { get; set; }
    public string VerifyProfile { get; set; } = "";
    public string? Gpu { get; set; }
    public string? TensorRtVersion { get; set; }
    public string StartedAt { get; set; } = "";
    public string FinishedAt { get; set; } = "";
    /// <summary>批量开始时（处理第一张图前）是否直接复用了已有常驻 TRT 实例。</summary>
    public bool EngineReusedAtFirstImage { get; set; }
    public int EngineCreateCount { get; set; }
    public int EngineReuseCount { get; set; }
    /// <summary>本次批量使用的配方是否命中共享紧凑表资产缓存（未重新校验 240 MiB 表）。</summary>
    public bool TableAssetCacheHit { get; set; }
    public int TableAssetHitCount { get; set; }
    public int TableAssetMissCount { get; set; }
    public UndistortionBatchSummary Summary { get; set; } = new();
    public List<UndistortionBatchRow> Images { get; set; } = [];
    [JsonIgnore] public string JsonPath { get; set; } = "";
    [JsonIgnore] public string CsvPath { get; set; } = "";
    [JsonIgnore] public string? TempDirectory { get; set; }
}
