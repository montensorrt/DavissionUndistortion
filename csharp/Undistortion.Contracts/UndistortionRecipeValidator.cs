using System.Security.Cryptography;

namespace Undistortion.Contracts;

public sealed record UndistortionValidationResult(bool Ok, IReadOnlyList<string> Issues)
{
    public string ToMessage(string prefix)
    {
        if (Ok) return prefix;
        return prefix + ":\n" + string.Join("\n", Issues.Select(x => " - " + x));
    }
}

public sealed class UndistortionReadiness
{
    public bool TableReady { get; init; }
    public bool DebugReady { get; init; }
    public bool ExportReady { get; init; }
    public IReadOnlyList<string> Missing { get; init; } = [];
    public string Summary()
    {
        if (ExportReady) return "配方就绪";
        if (TableReady) return "表就绪，运行参数未就绪";
        return "未就绪" + (Missing.Count > 0 ? "：缺 " + string.Join("；", Missing.Take(3)) : "");
    }
}

public static class UndistortionRecipeValidator
{
    public static UndistortionValidationResult Validate(UndistortionRecipe? recipe)
    {
        var issues = new List<string>();
        if (recipe is null)
        {
            issues.Add("配方为空");
            return new UndistortionValidationResult(false, issues);
        }

        UndistortionMeta meta = recipe.Meta ?? new UndistortionMeta();
        if (meta.Schema != UndistortionRecipe.CurrentSchema)
            issues.Add($"配方 schema 非法: {meta.Schema}");
        if (meta.SchemaVersion != UndistortionRecipe.CurrentSchemaVersion)
            issues.Add($"配方 schemaVersion 不支持: {meta.SchemaVersion}");

        UndistortionCalibrationSection cal = recipe.Calibration ?? new UndistortionCalibrationSection();
        if (cal.Width <= 0 || cal.Height <= 0)
            issues.Add($"宽高必须为正: {cal.Width}x{cal.Height}");
        if (cal.TableVariant != 1)
            issues.Add($"表变体不支持: {cal.TableVariant}");
        if (cal.Channels != 1)
            issues.Add($"通道数只支持 1: {cal.Channels}");
        ReadOnlySpan<byte> pack = cal.TablePack.Span;
        if (pack.Length == 0)
        {
            issues.Add("缺少紧凑表（TablePack）");
        }
        else if (!UndistortionTableContract.TryReadHeader(pack, out UndistortionTableInfo info, out string err))
        {
            issues.Add(err);
        }
        else
        {
            if (info.Width != cal.Width || info.Height != cal.Height)
                issues.Add($"表包宽高 {info.Width}x{info.Height} 与配方 {cal.Width}x{cal.Height} 不一致");
            if (cal.TableVariant != info.TableVariant || cal.Channels != info.Channels)
                issues.Add("表包 variant/channels 与配方不一致");
            if (cal.TableBytes != pack.Length)
                issues.Add($"tableBytes {cal.TableBytes} 与表包长度 {pack.Length} 不一致");
            if (cal.ValidPixels != info.ValidPixels || cal.OutOfBoundsPixels != info.OutOfBoundsPixels)
                issues.Add("配方 valid/outOfBounds 与表包不一致");
            string sha = Convert.ToHexString(SHA256.HashData(pack)).ToLowerInvariant();
            if (!string.Equals(cal.TableSha256, sha, StringComparison.OrdinalIgnoreCase))
                issues.Add("表包 SHA-256 与配方声明不一致（表被修改或损坏）");
            else if (!UndistortionTableContract.ValidateIndices(pack, info, out string idxErr))
                issues.Add(idxErr);
        }

        UndistortionRunSection run = recipe.Run ?? new UndistortionRunSection();
        if (run.DeviceId < 0)
            issues.Add($"DeviceId 不能为负: {run.DeviceId}");

        return new UndistortionValidationResult(issues.Count == 0, issues);
    }

    public static UndistortionValidationResult ValidateForDebug(UndistortionRecipe recipe) => Validate(recipe);
    public static UndistortionValidationResult ValidateForBatch(UndistortionRecipe recipe) => Validate(recipe);

    public static UndistortionReadiness GetReadiness(UndistortionRecipe? recipe)
    {
        UndistortionValidationResult v = Validate(recipe);
        bool ready = v.Ok;
        return new UndistortionReadiness
        {
            TableReady = ready,
            DebugReady = ready,
            ExportReady = ready,
            Missing = v.Issues.ToList(),
        };
    }

    public static void ThrowIfInvalid(UndistortionRecipe recipe, string message = "配方未就绪")
    {
        UndistortionValidationResult v = Validate(recipe);
        if (!v.Ok) throw new InvalidOperationException(v.ToMessage(message));
    }
}
