namespace Undistortion.Inference;

/// <summary>
/// 去畸变运行期配置（值类型）：紧凑表 + 宽高 + DeviceId。
/// 不包含矩阵目录；矩阵目录只在 <see cref="UndistortionTableBuilder"/> 构建表时出现。
/// </summary>
public readonly struct UndistortionConfig
{
    /// <summary>运行配置中由界面编辑的字段：只有 DeviceId；宽高在配方导入时确定。</summary>
    public static readonly string[] GuiEditableFields = [nameof(DeviceId)];

    /// <summary>运行配置中只读展示的字段：宽高。</summary>
    public static readonly string[] GuiReadOnlyFields = [nameof(Width), nameof(Height)];

    /// <summary>完整 UNDT 表包（64 B 头 + idx0/fu/fv）。</summary>
    public ReadOnlyMemory<byte> TablePack { get; init; }

    /// <summary>目标图宽度（必须等于表头宽度）。</summary>
    public int Width { get; init; }

    /// <summary>目标图高度（必须等于表头高度）。</summary>
    public int Height { get; init; }

    /// <summary>CUDA 设备号，默认 0。</summary>
    public int DeviceId { get; init; }

    /// <summary>字段级校验（不碰 GPU）。</summary>
    public void Validate()
    {
        if (TablePack.IsEmpty)
            throw new ArgumentException("TablePack 不能为空", nameof(TablePack));
        if (Width <= 0 || Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(Width), $"宽高必须为正，实际 {Width}x{Height}");
        if (DeviceId < 0)
            throw new ArgumentOutOfRangeException(nameof(DeviceId), $"设备号不能为负: {DeviceId}");

        UndistortionTablePack.Validate(TablePack.Span, scanIndices: false);
        UndistortionTablePack.ValidateDimensions(TablePack.Span, Width, Height);
    }

    public override string ToString() =>
        $"{Width}x{Height}, table={TablePack.Length}B, device={DeviceId}";
}
