using Undistortion.Contracts;
using Undistortion.Inference;

namespace Undistortion.GUI;

internal static class UiFormat
{
    public static string Recipe(UndistortionRecipe? recipe, UndistortionReadiness? readiness = null,
                                string? source = null, string? fileSha = null)
    {
        if (recipe is null) return "无配方";
        UndistortionCalibrationSection cal = recipe.Calibration;
        string tableSha = cal.TableSha256.Length > 16 ? cal.TableSha256[..16] + "…" : cal.TableSha256;
        string r = readiness?.Summary() ?? "-";
        var lines = new List<string>
        {
            $"就绪度: {r}",
            $"宽高: {cal.Width}×{cal.Height}    表: {cal.TableBytes / 1048576.0:F1} MiB (variant {cal.TableVariant}, {cal.Channels}ch)",
            $"表 SHA: {tableSha}    valid={cal.ValidPixels} / out={cal.OutOfBoundsPixels}    DeviceId={recipe.Run.DeviceId}",
            $"RecipeId: {(string.IsNullOrWhiteSpace(recipe.Meta.RecipeId) ? "-" : recipe.Meta.RecipeId)}    型号: {(string.IsNullOrWhiteSpace(recipe.Meta.ProductModel) ? "-" : recipe.Meta.ProductModel)}",
        };
        if (!string.IsNullOrWhiteSpace(source)) lines.Add("来源: " + source);
        if (!string.IsNullOrWhiteSpace(fileSha)) lines.Add("文件 SHA: " + fileSha);
        return string.Join(Environment.NewLine, lines);
    }

    public static string Timing(UndistortionTiming? t) =>
        t is null ? "-" : $"H2D {t.H2dMs:F2} ms · Infer {t.InferMs:F2} ms · D2H {t.D2hMs:F2} ms · Total {t.TotalMs:F2} ms";

    public static string Info(UndistortionInfo? i) =>
        i is null ? "-" : $"GPU: {i.GpuName} ({i.SmCount} SM)    TRT: {i.TensorRtVersion}    表显存: {i.TableBytes / 1048576.0:F1} MiB";
}
