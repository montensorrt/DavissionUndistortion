using System.Security.Cryptography;
using System.Text.Json;
using Undistortion.Contracts;
using Undistortion.Inference;
using Undistortion.Pipe;

// Undistortion.Test — V2 CLI / 回归入口
//   recipe  --matrix <dir> --width W --height H [--device D] --out <recipe.bin> [--temp <tmp>]
//   contract --matrix <dir> --width W --height H --out <recipe.bin> [--temp <tmp>]
//   run     --recipe <bin> --image <file> [--out <file>] [--temp <tmp>]
//   verify  --recipe <bin> --raw <dir> --out <dir> [--ref <dir>] [--profile strict|legacy] [--temp <tmp>]
//   reuse   --recipe <bin> --image <file> --raw <dir> --out <dir> [--json <summary.json>] [--temp <tmp>]

static string? Arg(string[] a, string key)
{
    for (int i = 0; i < a.Length - 1; i++)
        if (a[i] == key) return a[i + 1];
    return null;
}

static string Require(string[] a, string key)
    => Arg(a, key) ?? throw new ArgumentException("缺少参数 " + key);

static string[] Need(string[] a)
{
    string command = a.Length > 0 && !a[0].StartsWith("--", StringComparison.Ordinal) ? a[0] : "help";
    return [command, .. a.Skip(a.Length > 0 && !a[0].StartsWith("--", StringComparison.Ordinal) ? 1 : 0)];
}

static int ParseInt(string? text, int fallback)
    => int.TryParse(text, out int v) ? v : fallback;

static UndistortionPipe MakePipe(string[] a)
{
    string temp = Arg(a, "--temp")
        ?? Path.Combine(Environment.CurrentDirectory, "tmp", "undistortionV2-test");
    return new UndistortionPipe(new UndistortionPipeOptions { TempRoot = temp });
}

static string Resolve(string path) => Path.GetFullPath(path);

static async Task<int> ReuseCommand(string[] a)
{
    string recipePath = Resolve(Require(a, "--recipe"));
    string image = Resolve(Require(a, "--image"));
    string raw = Resolve(Require(a, "--raw"));
    string output = Resolve(Require(a, "--out"));
    string temp = Arg(a, "--temp") ?? Path.Combine(Environment.CurrentDirectory, "tmp", "undistortionV2-reuse");
    string? jsonPath = Arg(a, "--json") is { } jsonArg ? Resolve(jsonArg) : null;

    using var resources = new UndistortionRunResources();
    using var pipe = new UndistortionPipe(
        new UndistortionPipeOptions { TempRoot = temp }, resources);

    // 两次独立加载：Recipe 对象不同、表包内存块不同；共享缓存应按表 SHA 命中。
    UndistortionLoadedRecipe loadedA = UndistortionRecipeCodec.LoadWithHash(recipePath);
    UndistortionLoadedRecipe loadedB = UndistortionRecipeCodec.LoadWithHash(recipePath);
    var debugJob = new UndistortionDebugJob(image, null, recipePath, loadedA.FileSha256);
    var batchJob = new UndistortionBatchJob(raw, output, null, VerifyProfile.Strict, recipePath, loadedB.FileSha256);

    UndistortionPreflightResult p1 = pipe.PrecheckSingle(loadedA.Recipe, debugJob);
    if (!p1.Ok) throw new InvalidOperationException("调试预检失败: " + string.Join("; ", p1.Issues));
    UndistortionPreflightResult p2 = pipe.PrecheckBatch(loadedB.Recipe, batchJob);
    if (!p2.Ok) throw new InvalidOperationException("批量预检失败: " + string.Join("; ", p2.Issues));

    int tableMissAfterPrecheck = resources.TableAssetMissCount;
    int tableHitAfterPrecheck = resources.TableAssetHitCount;
    if (tableMissAfterPrecheck != 1 || tableHitAfterPrecheck < 1)
        throw new InvalidOperationException(
            $"共享表资产缓存未按预期复用：miss={tableMissAfterPrecheck} hit={tableHitAfterPrecheck}（期望 1 / ≥1）");

    using UndistortionDebugResult debug = await pipe.RunSingleAsync(loadedA.Recipe, debugJob);
    if (!debug.Ok) throw new InvalidOperationException("调试运行失败: " + debug.Message);
    int createsAfterDebug = resources.EngineCreateCount;
    if (createsAfterDebug != 1)
        throw new InvalidOperationException($"调试首次运行应只创建一次引擎，实际 {createsAfterDebug}");
    if (debug.EngineReused)
        throw new InvalidOperationException("调试首次运行不应复用未创建的引擎");

    UndistortionBatchReport report = await pipe.RunBatchAsync(loadedB.Recipe, batchJob);
    int createsAfterBatch = resources.EngineCreateCount;
    if (createsAfterBatch != createsAfterDebug)
        throw new InvalidOperationException(
            $"批量第一张图未复用调试常驻实例：调试后 create={createsAfterDebug}，批量后 create={createsAfterBatch}");
    if (!report.EngineReusedAtFirstImage)
        throw new InvalidOperationException("批量报告未标记 EngineReusedAtFirstImage");
    if (resources.EngineReuseCount < 1)
        throw new InvalidOperationException("共享实例未产生复用计数");
    if (!report.TableAssetCacheHit)
        throw new InvalidOperationException("批量未标记共享表资产缓存命中");

    var summary = new
    {
        recipe = recipePath,
        tableSha256 = loadedA.Recipe.Calibration.TableSha256,
        tableAssetMissCount = resources.TableAssetMissCount,
        tableAssetHitCount = resources.TableAssetHitCount,
        engineCreateCount = resources.EngineCreateCount,
        engineReuseCount = resources.EngineReuseCount,
        debugEngineReused = debug.EngineReused,
        debugTableAssetCacheHit = debug.TableAssetCacheHit,
        batchEngineReusedAtFirstImage = report.EngineReusedAtFirstImage,
        batchTableAssetCacheHit = report.TableAssetCacheHit,
        batchImages = report.Summary.Total,
        passed = true,
    };
    string text = JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true });
    if (jsonPath is not null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(jsonPath)!);
        File.WriteAllText(jsonPath, text);
    }
    Console.WriteLine("[reuse] PASS");
    Console.WriteLine(text);
    return 0;
}

static async Task<int> RecipeCommand(string[] a, bool withContract)
{
    using var pipe = MakePipe(a);
    string matrix = Resolve(Require(a, "--matrix"));
    int width = ParseInt(Arg(a, "--width"), 0);
    int height = ParseInt(Arg(a, "--height"), 0);
    int device = ParseInt(Arg(a, "--device"), 0);
    string output = Resolve(Require(a, "--out"));
    UndistortionRecipe recipe = await pipe.BuildRecipeFromMatrixDirectoryAsync(matrix, width, height);
    var session = new UndistortionSession();
    session.ReplaceDraft(recipe);
    session.CommitDeviceId(device);
    UndistortionExportResult exported = session.Export(output);
    Console.WriteLine($"[recipe] {exported.BinPath}");
    Console.WriteLine($"[recipe] table={recipe.Calibration.TableBytes / 1048576.0:F1} MiB, sha={recipe.Calibration.TableSha256}");
    Console.WriteLine($"[recipe] fileSha={exported.FileSha256}");

    if (!withContract) return 0;
    byte[] bytes = File.ReadAllBytes(exported.BinPath);
    UndistortionLoadedRecipe loaded = UndistortionRecipeCodec.FromBytes(bytes);
    UndistortionRecipeValidator.ThrowIfInvalid(loaded.Recipe, "round-trip 配方无效");
    if (loaded.Recipe.Calibration.TableSha256 != recipe.Calibration.TableSha256 ||
        loaded.Recipe.Run.DeviceId != device)
        throw new InvalidOperationException("UDR2 round-trip 字段不一致");

    byte[] bad = (byte[])bytes.Clone();
    bad[0] = (byte)'X';
    bool rejectedMagic = false;
    try { UndistortionRecipeCodec.FromBytes(bad); }
    catch (InvalidDataException) { rejectedMagic = true; }
    if (!rejectedMagic) throw new InvalidOperationException("UDR2 未拒绝错误 magic");

    byte[] badTable = (byte[])bytes.Clone();
    int tableStart = UndistortionRecipeCodec.HeaderBytes +
                     (int)BitConverter.ToUInt32(bytes, 12);
    badTable[tableStart + 64] ^= 0x01;
    bool rejectedTable = false;
    try { UndistortionRecipeCodec.FromBytes(badTable); }
    catch (InvalidDataException) { rejectedTable = true; }
    if (!rejectedTable) throw new InvalidOperationException("UDR2 未拒绝损坏的表包");

    Console.WriteLine("[contract] PASS (round-trip / bad magic / bad table)");
    return 0;
}

static async Task<int> RunCommand(string[] a)
{
    string recipePath = Resolve(Require(a, "--recipe"));
    string image = Resolve(Require(a, "--image"));
    string? output = Arg(a, "--out") is { } p ? Resolve(p) : null;
    var session = new UndistortionSession();
    session.LoadForRun(recipePath);
    using var pipe = MakePipe(a);
    var job = new UndistortionDebugJob(image, output, recipePath, session.LoadedRecipeHash);
    UndistortionPreflightResult pre = pipe.PrecheckSingle(session.LoadedRecipe!, job);
    if (!pre.Ok) { Console.Error.WriteLine("[run] " + string.Join("\n", pre.Issues)); return 2; }
    using UndistortionDebugResult result = await pipe.RunSingleAsync(session.LoadedRecipe!, job);
    if (!result.Ok) { Console.Error.WriteLine("[run] 失败: " + result.Message); return 1; }
    Console.WriteLine($"[run] {result.Width}x{result.Height} timing={result.Timing} switchTo={output ?? "-"}");
    return 0;
}

static async Task<int> VerifyCommand(string[] a)
{
    string recipePath = Resolve(Require(a, "--recipe"));
    string raw = Resolve(Require(a, "--raw"));
    string output = Resolve(Require(a, "--out"));
    string? reference = Arg(a, "--ref") is { } r ? Resolve(r) : null;
    VerifyProfile profile = string.Equals(Arg(a, "--profile"), "legacy", StringComparison.OrdinalIgnoreCase)
        ? VerifyProfile.LegacyTolerance
        : VerifyProfile.Strict;

    var session = new UndistortionSession();
    session.LoadForRun(recipePath);
    using var pipe = MakePipe(a);
    var job = new UndistortionBatchJob(raw, output, reference, profile, recipePath, session.LoadedRecipeHash);
    UndistortionPreflightResult pre = pipe.PrecheckBatch(session.LoadedRecipe!, job);
    if (pre.ReferenceMissing > 0)
        Console.WriteLine($"[verify] 参考缺失 {pre.ReferenceMissing} 张");
    if (!pre.Ok)
    {
        Console.Error.WriteLine("[verify] 预检失败:\n" + string.Join("\n", pre.Issues));
        return 2;
    }
    UndistortionBatchReport report = await pipe.RunBatchAsync(session.LoadedRecipe!, job);
    Console.WriteLine($"[verify] images={report.Summary.Total}, failed={report.Summary.ProcessingFailed}, " +
                      $"time={report.Summary.MeanTotalMs:F3} ms/avg");
    if (report.Summary.Verify is { } v)
    {
        Console.WriteLine($"[verify] profile={v.Profile} passed={v.Passed} compared={v.ImagesCompared} " +
                          $"missing={v.ReferenceMissing} diff={v.DiffPixels}/{v.PixelTotal} " +
                          $"ratio={v.DiffRatio:E3} max={v.MaxAbsDiff} ge2={v.CountGe2} psnrMin={v.PsnrMinDb?.ToString("F3") ?? "inf"}");
    }
    Console.WriteLine($"[verify] report={report.JsonPath}");
    if (report.Summary.Verify is not null)
        return report.Summary.Verify.Passed ? 0 : 1;
    return report.Summary.ProcessingFailed == 0 && !report.Summary.Cancelled ? 0 : 1;
}

string[] argv = Need(args);
string command = argv.Length > 0 ? argv[0] : "help";
try
{
    return command switch
    {
        "recipe" => await RecipeCommand(argv, withContract: false),
        "contract" => await RecipeCommand(argv, withContract: true),
        "run" => await RunCommand(argv),
        "verify" => await VerifyCommand(argv),
        "reuse" => await ReuseCommand(argv),
        _ => throw new ArgumentException("用法: Undistortion.Test <recipe|contract|run|verify|reuse> ..."),
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine("[fatal] " + ex.Message);
    return 1;
}
