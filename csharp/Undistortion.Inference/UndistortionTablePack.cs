using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Undistortion.Inference;

/// <summary>UNDT 表包头部（64 B，little-endian）。</summary>
public readonly record struct UndistortionTableHeader(
    int Width,
    int Height,
    int TableVariant,
    int Channels,
    long PixelCount,
    long ValidPixels,
    long OutOfBoundsPixels,
    long PayloadBytes);

/// <summary>V2 紧凑表包的结构校验与读取。原生层仍是最终安全边界。</summary>
public static class UndistortionTablePack
{
    public const int HeaderBytes = 64;
    public const ushort FormatVersion = 1;
    public const ushort HeaderSize = 64;
    public const int TableVariantF = 1;
    public const int Channels = 1;

    public static UndistortionTableHeader ParseHeader(ReadOnlySpan<byte> pack)
    {
        if (pack.Length < HeaderBytes)
            throw new UndistortionException(UndistErrorCode.TableInvalid, "UNDT 表包长度不足 64 B");
        if (!pack[..4].SequenceEqual("UNDT"u8))
            throw new UndistortionException(UndistErrorCode.TableInvalid, "UNDT 表包 magic 非法");

        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(pack[4..]);
        ushort headerSize = BinaryPrimitives.ReadUInt16LittleEndian(pack[6..]);
        if (version != FormatVersion)
            throw new UndistortionException(UndistErrorCode.TableVersion, $"UNDT formatVersion 不支持: {version}");
        if (headerSize != HeaderSize)
            throw new UndistortionException(UndistErrorCode.TableInvalid, $"UNDT headerSize 非法: {headerSize}");

        var header = new UndistortionTableHeader(
            BinaryPrimitives.ReadInt32LittleEndian(pack[8..]),
            BinaryPrimitives.ReadInt32LittleEndian(pack[12..]),
            BinaryPrimitives.ReadInt32LittleEndian(pack[16..]),
            BinaryPrimitives.ReadInt32LittleEndian(pack[20..]),
            BinaryPrimitives.ReadInt64LittleEndian(pack[24..]),
            BinaryPrimitives.ReadInt64LittleEndian(pack[32..]),
            BinaryPrimitives.ReadInt64LittleEndian(pack[40..]),
            BinaryPrimitives.ReadInt64LittleEndian(pack[48..]));
        long reserved = BinaryPrimitives.ReadInt64LittleEndian(pack[56..]);
        if (reserved != 0)
            throw new UndistortionException(UndistErrorCode.TableInvalid, "UNDT reserved 必须为 0");
        if (header.TableVariant != TableVariantF)
            throw new UndistortionException(UndistErrorCode.TableVersion, $"UNDT tableVariant 不支持: {header.TableVariant}");
        if (header.Channels != Channels)
            throw new UndistortionException(UndistErrorCode.TableInvalid, $"UNDT 只支持 channels=1，实际 {header.Channels}");
        return header;
    }

    public static void Validate(ReadOnlySpan<byte> pack, bool scanIndices)
    {
        UndistortionTableHeader h = ParseHeader(pack);
        if (h.Width <= 0 || h.Height <= 0)
            throw new UndistortionException(UndistErrorCode.TableInvalid, "UNDT 宽高非法");
        long expectedPixels = (long)h.Width * h.Height;
        if (h.PixelCount <= 0 || h.PixelCount != expectedPixels ||
            h.PixelCount > int.MaxValue - 16)
            throw new UndistortionException(UndistErrorCode.TableInvalid, "UNDT pixelCount 非法");
        if (h.ValidPixels < 0 || h.OutOfBoundsPixels < 0 ||
            h.ValidPixels + h.OutOfBoundsPixels != h.PixelCount)
            throw new UndistortionException(UndistErrorCode.TableInvalid, "UNDT valid/outOfBounds 统计非法");
        long expectedPayload = h.PixelCount * 12;
        if (h.PayloadBytes != expectedPayload ||
            pack.Length != HeaderBytes + expectedPayload)
            throw new UndistortionException(UndistErrorCode.TableInvalid, "UNDT 表包长度与 pixelCount 不一致");

        if (!scanIndices) return;
        int n = checked((int)h.PixelCount);
        ReadOnlySpan<int> idx = MemoryMarshal.Cast<byte, int>(pack.Slice(HeaderBytes, n * 4));
        long valid = 0;
        for (int i = 0; i < n; i++)
        {
            int v = idx[i];
            if (v == n) continue;
            if (v < 0 || v >= n)
                throw new UndistortionException(UndistErrorCode.TableInvalid, "UNDT idx0 超出 [0, N] 范围");
            valid++;
        }
        if (valid != h.ValidPixels)
            throw new UndistortionException(UndistErrorCode.TableInvalid, "UNDT idx0 与 validPixels 统计不一致");
    }

    public static void ValidateDimensions(ReadOnlySpan<byte> pack, int width, int height)
    {
        UndistortionTableHeader h = ParseHeader(pack);
        if (h.Width != width || h.Height != height)
            throw new UndistortionException(
                UndistErrorCode.TableInvalid,
                $"表包宽高 {h.Width}x{h.Height} 与配置 {width}x{height} 不一致");
    }
}
