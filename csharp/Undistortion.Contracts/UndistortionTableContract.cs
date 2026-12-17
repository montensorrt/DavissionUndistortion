using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Undistortion.Contracts;

internal readonly record struct UndistortionTableInfo(
    int Width,
    int Height,
    int TableVariant,
    int Channels,
    long PixelCount,
    long ValidPixels,
    long OutOfBoundsPixels,
    long PayloadBytes);

/// <summary>Contracts 不依赖算法库，这里保留一份 UDR2 校验所需的 UNDT 头部规则。</summary>
internal static class UndistortionTableContract
{
    public const int HeaderBytes = 64;

    public static bool TryReadHeader(ReadOnlySpan<byte> pack, out UndistortionTableInfo info, out string error)
    {
        info = default;
        error = "";
        if (pack.Length < HeaderBytes)
        {
            error = "UNDT 表包长度不足 64 B";
            return false;
        }
        if (pack[0] != (byte)'U' || pack[1] != (byte)'N' || pack[2] != (byte)'D' || pack[3] != (byte)'T')
        {
            error = "UNDT 表包 magic 非法";
            return false;
        }
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(pack.Slice(4));
        ushort headerSize = BinaryPrimitives.ReadUInt16LittleEndian(pack.Slice(6));
        if (version != 1)
        {
            error = $"UNDT formatVersion 不支持: {version}";
            return false;
        }
        if (headerSize != 64)
        {
            error = $"UNDT headerSize 非法: {headerSize}";
            return false;
        }
        int width = BinaryPrimitives.ReadInt32LittleEndian(pack.Slice(8));
        int height = BinaryPrimitives.ReadInt32LittleEndian(pack.Slice(12));
        int variant = BinaryPrimitives.ReadInt32LittleEndian(pack.Slice(16));
        int channels = BinaryPrimitives.ReadInt32LittleEndian(pack.Slice(20));
        long pixels = BinaryPrimitives.ReadInt64LittleEndian(pack.Slice(24));
        long valid = BinaryPrimitives.ReadInt64LittleEndian(pack.Slice(32));
        long oob = BinaryPrimitives.ReadInt64LittleEndian(pack.Slice(40));
        long payload = BinaryPrimitives.ReadInt64LittleEndian(pack.Slice(48));
        long reserved = BinaryPrimitives.ReadInt64LittleEndian(pack.Slice(56));
        if (width <= 0 || height <= 0)
        {
            error = "UNDT 表包宽高非法";
            return false;
        }
        if (variant != 1)
        {
            error = $"UNDT tableVariant 不支持: {variant}";
            return false;
        }
        if (channels != 1)
        {
            error = $"UNDT 只支持 channels=1，实际 {channels}";
            return false;
        }
        if (reserved != 0)
        {
            error = "UNDT reserved 必须为 0";
            return false;
        }
        long expectedPixels = (long)width * height;
        if (pixels <= 0 || pixels != expectedPixels || pixels > int.MaxValue - 16)
        {
            error = "UNDT pixelCount 非法或超出 int32 索引能力";
            return false;
        }
        if (valid < 0 || oob < 0 || valid + oob != pixels)
        {
            error = "UNDT valid/outOfBounds 统计非法";
            return false;
        }
        long expectedPayload = pixels * 12;
        if (payload != expectedPayload || pack.Length != HeaderBytes + expectedPayload)
        {
            error = "UNDT 表包长度与 pixelCount 不一致";
            return false;
        }
        info = new UndistortionTableInfo(width, height, variant, channels, pixels, valid, oob, payload);
        return true;
    }

    public static bool ValidateIndices(ReadOnlySpan<byte> pack, UndistortionTableInfo info, out string error)
    {
        error = "";
        int n = checked((int)info.PixelCount);
        ReadOnlySpan<int> idx = MemoryMarshal.Cast<byte, int>(pack.Slice(HeaderBytes, n * 4));
        long valid = 0;
        for (int i = 0; i < n; i++)
        {
            int v = idx[i];
            if (v == n) continue;
            if (v < 0 || v >= n)
            {
                error = "UNDT idx0 超出 [0, N] 范围";
                return false;
            }
            valid++;
        }
        if (valid != info.ValidPixels)
        {
            error = "UNDT idx0 与 validPixels 统计不一致";
            return false;
        }
        return true;
    }
}
