using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Undistortion.Inference;

/// <summary>一次矩阵目录构建的结果（紧凑表包）。</summary>
public sealed class UndistortionTableBuildResult
{
    public required byte[] Pack { get; init; }
    public required UndistortionTableHeader Header { get; init; }
    public required string Sha256Hex { get; init; }
    public int Width => Header.Width;
    public int Height => Header.Height;
    public int TableBytes => Pack.Length;
}

/// <summary>矩阵目录（12 个原始矩阵）→ UNDT 紧凑表（纯 CPU 阶段，不创建 TRT 引擎）。</summary>
public static class UndistortionTableBuilder
{
    public static UndistortionTableBuildResult BuildFromDirectory(string matrixDirectory, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(matrixDirectory))
            throw new ArgumentException("矩阵目录不能为空", nameof(matrixDirectory));
        if (!Directory.Exists(matrixDirectory))
            throw new DirectoryNotFoundException($"矩阵目录不存在: {matrixDirectory}");
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "宽高必须为正");

        byte[] error = new byte[2048];
        IntPtr nativePack = IntPtr.Zero;
        try
        {
            int rc = NativeMethods.undist_build_table_pack(
                matrixDirectory, width, height, out nativePack, out long packSize,
                error, error.Length);
            if (rc != (int)UndistErrorCode.Ok)
            {
                string msg = NativeMethods.DecodeErrorBuffer(error);
                throw new UndistortionException((UndistErrorCode)rc,
                    string.IsNullOrWhiteSpace(msg) ? "紧凑表构建失败" : msg);
            }
            if (nativePack == IntPtr.Zero || packSize <= 0)
                throw new UndistortionException(UndistErrorCode.TableInvalid, "原生构建器返回了空表包");
            if (packSize > int.MaxValue)
                throw new UndistortionException(UndistErrorCode.OutOfMemory, "表包超过托管数组上限");
            var pack = new byte[(int)packSize];
            Marshal.Copy(nativePack, pack, 0, pack.Length);
            UndistortionTablePack.Validate(pack, scanIndices: true);
            UndistortionTableHeader header = UndistortionTablePack.ParseHeader(pack);
            if (header.Width != width || header.Height != height)
                throw new UndistortionException(UndistErrorCode.TableInvalid, "原生表包宽高与请求不一致");
            return new UndistortionTableBuildResult
            {
                Pack = pack,
                Header = header,
                Sha256Hex = Convert.ToHexString(SHA256.HashData(pack)).ToLowerInvariant(),
            };
        }
        finally
        {
            if (nativePack != IntPtr.Zero) NativeMethods.undist_free_table_pack(nativePack);
        }
    }
}
