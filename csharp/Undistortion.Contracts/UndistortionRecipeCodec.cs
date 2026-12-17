using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Undistortion.Contracts;

/// <summary>UDR2 容器：metadata JSON + UNDT 紧凑表。V2 运行期不需要矩阵目录。</summary>
public static class UndistortionRecipeCodec
{
    public const string Magic = "UDR2";
    public const ushort ContainerVersion = 1;
    public const ushort SchemaVersion = 1;
    public const int HeaderBytes = 88;
    private const int MetadataCodecJson = 1;
    private const long MaxMetadataBytes = 4L * 1024 * 1024;
    private const long MaxTableBytes = 2L * 1024 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static byte[] ToBytes(UndistortionRecipe recipe)
    {
        UndistortionRecipeValidator.ThrowIfInvalid(recipe, "配方未就绪，拒绝导出");
        UndistortionCalibrationSection cal = recipe.Calibration;
        ReadOnlySpan<byte> table = cal.TablePack.Span;
        if ((long)table.Length > MaxTableBytes)
            throw new InvalidDataException("紧凑表超过 2 GiB 上限");
        byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(recipe, JsonOptions);
        if (metadata.Length > MaxMetadataBytes)
            throw new InvalidDataException("配方 metadata 超过 4 MiB 上限");

        byte[] metadataSha = SHA256.HashData(metadata);
        byte[] tableSha = SHA256.HashData(table);

        using var ms = new MemoryStream(HeaderBytes + metadata.Length + table.Length);
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Encoding.ASCII.GetBytes(Magic));
            w.Write(ContainerVersion);
            w.Write(SchemaVersion);
            w.Write((byte)MetadataCodecJson);
            w.Write((byte)0);
            w.Write((ushort)0);
            w.Write((uint)metadata.Length);
            w.Write((ulong)table.Length);
            w.Write(metadataSha);
            w.Write(tableSha);
            w.Write(metadata);
            w.Write(table);
        }
        return ms.ToArray();
    }

    public static UndistortionLoadedRecipe FromBytes(byte[] bytes)
    {
        if (bytes.Length < HeaderBytes)
            throw new InvalidDataException("配方文件过短，不是有效的 UDR2 容器");
        string magic = Encoding.ASCII.GetString(bytes, 0, 4);
        if (magic != Magic)
            throw new InvalidDataException($"不是 UndistortionV2 配方（magic={magic}，期望 {Magic}）");
        ushort container = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4));
        ushort schema = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6));
        byte codec = bytes[8];
        byte flags = bytes[9];
        ushort reserved = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10));
        uint metadataLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12));
        ulong tableLength = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(16));
        byte[] metadataSha = bytes.AsSpan(24, 32).ToArray();
        byte[] tableSha = bytes.AsSpan(56, 32).ToArray();

        if (container != ContainerVersion)
            throw new InvalidDataException($"不支持的容器版本 {container}（期望 {ContainerVersion}）");
        if (schema != SchemaVersion)
            throw new InvalidDataException($"不支持的 schema 版本 {schema}（期望 {SchemaVersion}）");
        if (codec != MetadataCodecJson)
            throw new InvalidDataException($"不支持的 metadata codec {codec}");
        if (flags != 0 || reserved != 0)
            throw new InvalidDataException("UDR2 flags/reserved 必须为 0");
        if (metadataLength > MaxMetadataBytes)
            throw new InvalidDataException("metadataLength 超过 4 MiB 上限");
        if (tableLength > (ulong)MaxTableBytes)
            throw new InvalidDataException("tableLength 超过 2 GiB 上限");
        ulong total = (ulong)HeaderBytes + metadataLength + tableLength;
        if (total != (ulong)bytes.Length)
            throw new InvalidDataException("UDR2 文件长度与头中的 metadata/table 长度不一致");

        int metaStart = HeaderBytes;
        int tableStart = metaStart + (int)metadataLength;
        byte[] metadata = bytes.AsSpan(metaStart, (int)metadataLength).ToArray();
        byte[] table = bytes.AsSpan(tableStart, (int)tableLength).ToArray();
        if (!SHA256.HashData(metadata).AsSpan().SequenceEqual(metadataSha))
            throw new InvalidDataException("配方 metadata SHA-256 校验失败（文件被修改/损坏）");
        if (!SHA256.HashData(table).AsSpan().SequenceEqual(tableSha))
            throw new InvalidDataException("配方表包 SHA-256 校验失败（文件被修改/损坏）");

        UndistortionRecipe recipe = JsonSerializer.Deserialize<UndistortionRecipe>(metadata, JsonOptions)
            ?? throw new InvalidDataException("配方 metadata 为空");
        if (recipe.Meta.Schema != UndistortionRecipe.CurrentSchema ||
            recipe.Meta.SchemaVersion != UndistortionRecipe.CurrentSchemaVersion)
            throw new InvalidDataException($"配方 schema 不匹配: {recipe.Meta.Schema} v{recipe.Meta.SchemaVersion}");
        recipe.Calibration.TablePack = table;
        UndistortionRecipeValidator.ThrowIfInvalid(recipe, "配方校验失败");
        return new UndistortionLoadedRecipe(recipe, "", Convert.ToHexString(metadataSha).ToLowerInvariant());
    }

    public static UndistortionLoadedRecipe LoadWithHash(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        UndistortionLoadedRecipe loaded = FromBytes(bytes);
        return loaded with { FileSha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
    }

    internal static string Save(UndistortionRecipe recipe, string path)
    {
        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full) ?? Directory.GetCurrentDirectory();
        Directory.CreateDirectory(dir);
        byte[] bytes = ToBytes(recipe);
        string temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, full, overwrite: true);
            return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
