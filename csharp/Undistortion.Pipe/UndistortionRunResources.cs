using System.Diagnostics;
using Undistortion.Contracts;
using Undistortion.Inference;

namespace Undistortion.Pipe;

/// <summary>
/// 一份共享的去畸变“模板资产”：紧凑表（与产品/图片无关的标定权重）。
/// 外层 Recipe 仍持有同一表包；本对象缓存校验结果与只读引用，跨页面/跨批次共享。
/// </summary>
public sealed class UndistortionTableAsset
{
    public string TableSha256 { get; }
    public int Width { get; }
    public int Height { get; }
    public long TableBytes { get; }
    public long ValidPixels { get; }
    public long OutOfBoundsPixels { get; }
    public ReadOnlyMemory<byte> TablePack { get; }
    public UndistortionTableHeader Header { get; }

    internal UndistortionTableAsset(UndistortionRecipe recipe)
    {
        UndistortionCalibrationSection cal = recipe.Calibration;
        Header = UndistortionTablePack.ParseHeader(cal.TablePack.Span);
        TableSha256 = cal.TableSha256;
        Width = cal.Width;
        Height = cal.Height;
        TableBytes = cal.TablePack.Length;
        ValidPixels = cal.ValidPixels;
        OutOfBoundsPixels = cal.OutOfBoundsPixels;
        TablePack = cal.TablePack;
    }

    /// <summary>仅比较表身份与配方字段；不重做 240 MiB SHA/索引扫描。表字节以缓存资产为准。</summary>
    public bool Matches(UndistortionRecipe? recipe)
    {
        if (recipe?.Meta is null || recipe.Calibration is null || recipe.Run is null) return false;
        if (recipe.Meta.Schema != UndistortionRecipe.CurrentSchema ||
            recipe.Meta.SchemaVersion != UndistortionRecipe.CurrentSchemaVersion) return false;
        UndistortionCalibrationSection cal = recipe.Calibration;
        if (cal.Width != Width || cal.Height != Height) return false;
        if (cal.TableVariant != Header.TableVariant || cal.Channels != Header.Channels) return false;
        if (cal.ValidPixels != ValidPixels || cal.OutOfBoundsPixels != OutOfBoundsPixels) return false;
        if (cal.TableBytes != TableBytes) return false;
        if (cal.TablePack.Length != TablePack.Length) return false;
        if (!string.Equals(cal.TableSha256, TableSha256, StringComparison.OrdinalIgnoreCase)) return false;
        // 防止“声明同一 SHA、实际字节不同”的伪造配方在缓存命中时绕过完整校验。
        // 向量化字节比较远快于重做 SHA-256 + idx 全表扫描，同时保持缓存内容可信。
        return cal.TablePack.Span.SequenceEqual(TablePack.Span);
    }
}

/// <summary>
/// 宿主/页面共享的运行期资源，对应 stitchMappingV2 的 StitchRunResources：
/// <list type="bullet">
///   <item>共享常驻 Undistorter（TRT 引擎 + GPU 表）——同键跨调试/批量/多次运行复用；</item>
///   <item>共享紧凑表资产缓存——同一表指纹的对象只校验一次，跨不同 Recipe 实例复用；</item>
///   <item>运行串行锁——同一常驻实例上的操作排队执行。</item>
/// </list>
/// </summary>
public sealed class UndistortionRunResources : IDisposable
{
    private readonly object _gate = new();
    private UndistortionTableAsset? _tableAsset;
    private Undistorter? _engine;
    private EngineKey? _engineKey;
    private bool _disposed;

    private int _engineCreates;
    private int _engineReuses;
    private int _tableHits;
    private int _tableMisses;
    private bool _lastEngineReused;
    private bool _lastTableAssetHit;
    private double _lastEngineCreateMs;

    public int EngineCreateCount { get { lock (_gate) return _engineCreates; } }
    public int EngineReuseCount { get { lock (_gate) return _engineReuses; } }
    public int TableAssetHitCount { get { lock (_gate) return _tableHits; } }
    public int TableAssetMissCount { get { lock (_gate) return _tableMisses; } }
    public bool LastEngineReused { get { lock (_gate) return _lastEngineReused; } }
    public bool LastTableAssetCacheHit { get { lock (_gate) return _lastTableAssetHit; } }
    public double LastEngineCreateMs { get { lock (_gate) return _lastEngineCreateMs; } }
    public bool HasEngine { get { lock (_gate) return _engine is not null; } }
    public string? CurrentTableSha256 { get { lock (_gate) return _tableAsset?.TableSha256; } }
    public UndistortionInfo? CurrentEngineInfo { get { lock (_gate) return _engine?.Info; } }

    /// <summary>独占运行权：同一常驻实例上的去畸变操作串行执行。</summary>
    internal IDisposable Acquire()
    {
        Monitor.Enter(_gate);
        return new Releaser(_gate);
    }

    /// <summary>共享表资产请求：命中缓存时不重做 240 MiB 的表 SHA/索引校验。</summary>
    internal UndistortionValidationResult ValidateRecipe(UndistortionRecipe? recipe, Action<string>? log = null)
    {
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UndistortionRunResources));
            return ValidateRecipeLocked(recipe, log);
        }
    }

    internal UndistortionTableAsset GetTableAsset(UndistortionRecipe recipe, Action<string>? log = null)
    {
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UndistortionRunResources));
            UndistortionValidationResult v = ValidateRecipeLocked(recipe, log);
            if (!v.Ok) throw new InvalidOperationException(v.ToMessage("配方未就绪"));
            return _tableAsset!;
        }
    }

    /// <summary>取共享常驻实例；表 SHA/宽高/DeviceId 一致时直接复用，否则重建。</summary>
    internal Undistorter EnsureEngine(UndistortionTableAsset asset, UndistortionConfig config, Action<string>? log = null)
    {
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UndistortionRunResources));
            var key = new EngineKey(asset.TableSha256, asset.Width, asset.Height, config.DeviceId);
            if (_engine is not null && _engineKey == key)
            {
                _engineReuses++;
                _lastEngineReused = true;
                _lastEngineCreateMs = 0;
                log?.Invoke($"[engine] 常驻实例复用（未重建 TRT；表 SHA={(asset.TableSha256.Length > 12 ? asset.TableSha256[..12] : asset.TableSha256)}…，" +
                            $"{asset.Width}x{asset.Height}，device={config.DeviceId}）");
                return _engine;
            }

            // 先释放旧实例，避免新实例创建失败后误以为旧句柄仍可复用。
            _engine?.Dispose();
            _engine = null;
            _engineKey = null;
            _lastEngineReused = false;
            var watch = Stopwatch.StartNew();
            Undistorter created;
            try
            {
                created = new Undistorter(config);
            }
            catch
            {
                _lastEngineCreateMs = 0;
                throw;
            }
            watch.Stop();
            _engine = created;
            _engineKey = key;
            _engineCreates++;
            _lastEngineCreateMs = watch.Elapsed.TotalMilliseconds;
            log?.Invoke($"[engine] 常驻实例新建（表 SHA={(asset.TableSha256.Length > 12 ? asset.TableSha256[..12] : asset.TableSha256)}…，" +
                        $"{asset.Width}x{asset.Height}，device={config.DeviceId}，耗时 {_lastEngineCreateMs:F0} ms）");
            return created;
        }
    }

    /// <summary>可选预热入口：保证后续第一次批量运行直接复用（调用方自愿承担 TRT 初始化耗时）。</summary>
    public void WarmUp(UndistortionRecipe recipe, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UndistortionRunResources));
            UndistortionValidationResult v = ValidateRecipeLocked(recipe, log);
            if (!v.Ok) throw new InvalidOperationException(v.ToMessage("配方未就绪"));
            UndistortionTableAsset asset = _tableAsset!;
            UndistortionConfig config = UndistortionAdapters.BuildConfig(asset, recipe.Run.DeviceId);
            EnsureEngine(asset, config, log);
        }
    }

    private UndistortionValidationResult ValidateRecipeLocked(UndistortionRecipe? recipe, Action<string>? log)
    {
        if (recipe is null) return new UndistortionValidationResult(false, ["配方为空"]);
        bool deviceOk = recipe.Run is { DeviceId: >= 0 };
        if (_tableAsset is not null && deviceOk && _tableAsset.Matches(recipe))
        {
            _tableHits++;
            _lastTableAssetHit = true;
            log?.Invoke($"[assets] 紧凑表资产缓存命中（表 SHA={(TableShaShort(_tableAsset.TableSha256))}…；未重做 SHA/idx 全表校验）");
            return new UndistortionValidationResult(true, []);
        }

        _tableMisses++;
        _lastTableAssetHit = false;
        UndistortionValidationResult validation = UndistortionRecipeValidator.Validate(recipe);
        if (!validation.Ok) return validation;
        _tableAsset = new UndistortionTableAsset(recipe);
        log?.Invoke($"[assets] 紧凑表资产建立（表 SHA={TableShaShort(_tableAsset.TableSha256)}…，{_tableAsset.Width}x{_tableAsset.Height}，" +
                    $"{_tableAsset.TableBytes / 1048576.0:F1} MiB）");
        return validation;
    }

    private static string TableShaShort(string sha) => sha.Length > 12 ? sha[..12] : sha;

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _engine?.Dispose();
            _engine = null;
            _engineKey = null;
            _tableAsset = null;
        }
    }

    private readonly record struct EngineKey(string TableSha256, int Width, int Height, int DeviceId);

    private sealed class Releaser : IDisposable
    {
        private object? _gate;
        public Releaser(object gate) => _gate = gate;
        public void Dispose()
        {
            object? gate = Interlocked.Exchange(ref _gate, null);
            if (gate is not null) Monitor.Exit(gate);
        }
    }
}
