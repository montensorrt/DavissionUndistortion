using Undistortion.Contracts;
using Undistortion.Inference;

namespace Undistortion.Pipe;

public sealed class UndistortionPipeOptions
{
    public string TempRoot { get; init; } = "";
    public int TempRetentionDays { get; init; } = 7;
}

/// <summary>Recipe + 本次 Job 上下文 → 临时 UndistortionConfig。</summary>
public static class UndistortionAdapters
{
    public static UndistortionConfig BuildConfig(UndistortionRecipe recipe, UndistortionJobContext job)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(job);
        UndistortionRecipeValidator.ThrowIfInvalid(recipe, "配方未就绪");
        return BuildConfig(recipe);
    }

    public static UndistortionConfig BuildConfig(UndistortionRecipe recipe) =>
        BuildConfigCore(recipe);

    /// <summary>共享表资产已校验时使用：只从缓存资产构造 Config，不再重扫 240 MiB 表。</summary>
    internal static UndistortionConfig BuildConfig(UndistortionTableAsset asset, int deviceId)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return new UndistortionConfig
        {
            TablePack = asset.TablePack,
            Width = asset.Width,
            Height = asset.Height,
            DeviceId = deviceId,
        };
    }

    private static UndistortionConfig BuildConfigCore(UndistortionRecipe recipe)
    {
        return new UndistortionConfig
        {
            TablePack = recipe.Calibration.TablePack,
            Width = recipe.Calibration.Width,
            Height = recipe.Calibration.Height,
            DeviceId = recipe.Run.DeviceId,
        };
    }
}
