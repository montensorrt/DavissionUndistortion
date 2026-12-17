using System.Text.Json.Serialization;

namespace Undistortion.Contracts;

/// <summary>去畸变配方草稿（由 Session 持有，导出为 UDR2 .bin）。</summary>
public sealed class UndistortionRecipe
{
    public const string CurrentSchema = "davisson.undistortion";
    public const int CurrentSchemaVersion = 1;

    public UndistortionMeta Meta { get; set; } = new();
    public UndistortionCalibrationSection Calibration { get; set; } = new();
    public UndistortionRunSection Run { get; set; } = new();
}

public sealed class UndistortionMeta
{
    public string Schema { get; set; } = UndistortionRecipe.CurrentSchema;
    public int SchemaVersion { get; set; } = UndistortionRecipe.CurrentSchemaVersion;
    public string RecipeId { get; set; } = "";
    public string ProductModel { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public string ToolVersion { get; set; } = "v2";
    public string Notes { get; set; } = "";
}

public sealed class UndistortionCalibrationSection
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int TableVariant { get; set; } = 1;
    public int Channels { get; set; } = 1;
    public long ValidPixels { get; set; }
    public long OutOfBoundsPixels { get; set; }
    public long TableBytes { get; set; }
    public string TableSha256 { get; set; } = "";

    /// <summary>
    /// 完整 UNDT 表包（只读内存）。只写入 UDR2 的二进制区，不进入 metadata JSON。
    /// 运行期共享资产缓存按表 SHA/长度/宽高匹配；不通过可写数组公开表内容，避免缓存命中期间被外部改写。
    /// </summary>
    [JsonIgnore]
    public ReadOnlyMemory<byte> TablePack { get; set; } = ReadOnlyMemory<byte>.Empty;
}

public sealed class UndistortionRunSection
{
    public int DeviceId { get; set; }
}

public sealed record UndistortionLoadedRecipe(
    UndistortionRecipe Recipe,
    string FileSha256,
    string MetadataSha256);

public sealed record UndistortionExportResult(
    string BinPath,
    string FileSha256,
    UndistortionRecipe Recipe);
