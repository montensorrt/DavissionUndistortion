using Undistortion.Contracts;
using Undistortion.Pipe;
using Undistortion.Tools;

// Undistortion.Tools — V2 离线 CLI
//   verify --recipe <bin> --raw <dir> --out <dir> [--ref <dir>] [--profile strict|legacy]
//   batch  --recipe <bin> --raw <dir> --out <dir> [V1 bracket-renaming production semantics]

static string? Arg(string[] a, string key)
{
    for (int i = 0; i < a.Length - 1; i++)
        if (a[i] == key) return a[i + 1];
    return null;
}

static string Require(string[] a, string key) =>
    Arg(a, key) ?? throw new ArgumentException("缺少参数 " + key);

static async Task<int> VerifyAsync(string[] a)
{
    string recipePath = Path.GetFullPath(Require(a, "--recipe"));
    string raw = Path.GetFullPath(Require(a, "--raw"));
    string output = Path.GetFullPath(Require(a, "--out"));
    string? reference = Arg(a, "--ref") is { } r ? Path.GetFullPath(r) : null;
    VerifyProfile profile = string.Equals(Arg(a, "--profile"), "legacy", StringComparison.OrdinalIgnoreCase)
        ? VerifyProfile.LegacyTolerance
        : VerifyProfile.Strict;
    string temp = Arg(a, "--temp")
        ?? Path.Combine(Environment.CurrentDirectory, "tmp", "undistortionV2-tools");
    string? json = Arg(a, "--json") is { } j ? Path.GetFullPath(j) : null;

    var session = new UndistortionSession();
    session.LoadForRun(recipePath);
    using var pipe = new UndistortionPipe(new UndistortionPipeOptions { TempRoot = temp });
    var job = new UndistortionBatchJob(raw, output, reference, profile, recipePath, session.LoadedRecipeHash);
    UndistortionPreflightResult pre = pipe.PrecheckBatch(session.LoadedRecipe!, job);
    if (pre.ReferenceMissing > 0) Console.WriteLine($"[verify] 参考缺失 {pre.ReferenceMissing} 张");
    if (!pre.Ok)
    {
        Console.Error.WriteLine("[verify] 预检失败:\n" + string.Join("\n", pre.Issues));
        return 2;
    }
    UndistortionBatchReport report = await pipe.RunBatchAsync(session.LoadedRecipe!, job);
    Console.WriteLine($"[verify] images={report.Summary.Total}, failed={report.Summary.ProcessingFailed}, " +
                      $"mean={report.Summary.MeanTotalMs:F3} ms");
    if (report.Summary.Verify is { } v)
    {
        Console.WriteLine($"[verify] profile={v.Profile} passed={v.Passed} compared={v.ImagesCompared} missing={v.ReferenceMissing} " +
                          $"diff={v.DiffPixels}/{v.PixelTotal} ratio={v.DiffRatio:E3} max={v.MaxAbsDiff} ge2={v.CountGe2} " +
                          $"psnrMin={v.PsnrMinDb?.ToString("F3") ?? "inf"}");
    }
    Console.WriteLine($"[verify] report={report.JsonPath}");
    if (json is not null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(json)!);
        File.Copy(report.JsonPath, json, overwrite: true);
        Console.WriteLine($"[verify] json={json}");
    }
    if (report.Summary.Verify is not null) return report.Summary.Verify.Passed ? 0 : 1;
    return report.Summary.ProcessingFailed == 0 && !report.Summary.Cancelled ? 0 : 1;
}

string command = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : "help";
if (command == "batch")
    return BatchRunner.Run(args.Skip(1).ToArray());
if (command != "verify")
{
    Console.WriteLine("用法: Undistortion.Tools verify --recipe <bin> --raw <dir> --out <dir> [--ref <dir>] [--profile strict|legacy] [--json <file>]");
    Console.WriteLine(BatchRunner.Usage);
    return 2;
}
try
{
    return await VerifyAsync(args.Skip(1).ToArray());
}
catch (Exception ex)
{
    Console.Error.WriteLine("[fatal] " + ex.Message);
    return 1;
}
