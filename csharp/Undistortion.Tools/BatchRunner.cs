using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenCvSharp;
using Undistortion.Inference;

namespace Undistortion.Tools;

/// <summary>
/// <c>batch</c> 子命令：批量去畸变 + 按规则改名 + 保持目录结构。
///
/// <para><b>输入输出约定</b></para>
/// <code>
/// 输入 : &lt;raw&gt;\A1\Davisson[N9N8...][Davisson_2D_AOI][EBRDA061-BAV8D6G][APD2644021_A1_PIC_1_1][165949_03112026].bmp
/// 输出 : &lt;out&gt;\A1\APD2644021_A1_PIC_1_1.png
/// </code>
/// <list type="bullet">
///   <item>递归遍历 <c>--raw</c> 下所有匹配 <c>--pattern</c>（默认 <c>*.bmp</c>）的文件；</item>
///   <item>输出目录 = <c>--out</c> + 输入文件相对于 <c>--raw</c> 的目录部分（<b>结构 1:1 不变</b>）；</item>
///   <item>输出文件名 = 原文件名第 <c>--name-bracket</c>（默认 4，1 起）个中括号内容 + <c>--ext</c>（默认 .png）；
///         中括号不足时回退为原文件名（同时计数告警，便于发现异常命名）；</item>
///   <item>输出路径撞车（同一目录下改名后重名）直接报错退出，不静默覆盖。</item>
/// </list>
///
/// <para><b>其它</b>：<c>--skip-existing</c> 断点续跑；<c>--json</c> 写报告（默认不写，避免污染输出目录）；
/// 尺寸取自首图（必须与矩阵一致，原生会再校验一次）。</para>
/// </summary>
public static class BatchRunner
{
    /// <summary>文件名中的中括号段：[内容]</summary>
    private static readonly Regex BracketRegex = new(@"\[([^\]]*)\]", RegexOptions.Compiled);

    public const string Usage =
        "用法: Undistortion.Tools batch --raw <目录> --out <目录> [--matrix <矩阵目录>]\n" +
        "         [--pattern *.bmp] [--ext .png] [--name-bracket 4] [--png-compression 1]\n" +
        "         [--skip-existing] [--no-recursive] [--limit N] [--json <报告文件>] [--device 0]\n" +
        "      --matrix 省略时用 <exe目录>\\botong25\n" +
        "      输出 = <out>\\<相对目录>\\<第4个中括号内容><ext>，目录结构与 <raw> 一致";

    /// <summary>执行 batch；返回进程退出码（0 成功 / 2 参数错 / 3 数据错 / 4 写盘错）。</summary>
    public static int Run(string[] args)
    {
        // ---------------- 参数 ----------------
        string? rawArg = Arg(args, "--raw");
        string? outArg = Arg(args, "--out");
        if (rawArg is null || outArg is null)
        {
            Console.WriteLine(Usage);
            return 2;
        }

        string rawDir = Path.GetFullPath(rawArg);
        string outDir = Path.GetFullPath(outArg);
        if (!Directory.Exists(rawDir))
        {
            Console.Error.WriteLine($"--raw 目录不存在: {rawDir}");
            return 2;
        }

        // 默认矩阵位置：exe 同级 botong25（与 Test / verify 一致）
        string matrixDir = ResolveFromExeDir(Arg(args, "--matrix") ?? "botong25");
        if (!Directory.Exists(matrixDir))
        {
            Console.Error.WriteLine($"矩阵目录不存在: {matrixDir}");
            Console.Error.WriteLine("把 botong25（12 个 .bin）放到 exe 同级目录，或用 --matrix 指定绝对路径。");
            return 2;
        }

        string pattern = Arg(args, "--pattern") ?? "*.bmp";
        string ext = NormalizeExt(Arg(args, "--ext") ?? ".png");
        int nameBracket = int.TryParse(Arg(args, "--name-bracket") ?? "4", out int nb) ? nb : 4;
        int pngLevel = int.TryParse(Arg(args, "--png-compression") ?? "1", out int pl) ? Math.Clamp(pl, 0, 9) : 1;
        bool skipExisting = HasFlag(args, "--skip-existing");
        bool recursive = !HasFlag(args, "--no-recursive");
        int limit = int.TryParse(Arg(args, "--limit") ?? "0", out int lim) ? lim : 0;
        int device = int.TryParse(Arg(args, "--device") ?? "0", out int dev) ? dev : 0;
        string? jsonPath = Arg(args, "--json");

        if (nameBracket < 1)
        {
            Console.Error.WriteLine($"--name-bracket 必须 >= 1，实际 {nameBracket}");
            return 2;
        }

        // ---------------- 收集文件 + 计算输出路径 ----------------
        SearchOption search = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        string[] files = Directory.EnumerateFiles(rawDir, pattern, search)
            .OrderBy(p => Path.GetRelativePath(rawDir, p), StringComparer.Ordinal)
            .ToArray();
        if (limit > 0 && files.Length > limit) files = files[..limit];
        if (files.Length == 0)
        {
            Console.Error.WriteLine($"目录没有匹配 {pattern} 的文件: {rawDir}");
            return 3;
        }

        var jobs = new List<(string InPath, string OutPath, string Relative)>(files.Length);
        var byOut = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int fallbackNames = 0;
        foreach (string inPath in files)
        {
            string rel = Path.GetRelativePath(rawDir, inPath);
            string relDir = Path.GetDirectoryName(rel) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(inPath);
            string name = ExtractBracketName(stem, nameBracket, out bool parsed);
            if (!parsed) fallbackNames++;

            string outPath = Path.Combine(outDir, relDir, name + ext);
            if (byOut.TryGetValue(outPath, out string? first))
            {
                Console.Error.WriteLine("输出重名，拒绝覆盖：");
                Console.Error.WriteLine($"  {first}");
                Console.Error.WriteLine($"  {inPath}");
                Console.Error.WriteLine($"  → 同一个输出 {outPath}");
                return 3;
            }
            byOut[outPath] = inPath;
            jobs.Add((inPath, outPath, rel));
        }

        // ---------------- 初始化去畸变 ----------------
        using Mat probe = Cv2.ImRead(jobs[0].InPath, ImreadModes.Grayscale);
        if (probe.Empty())
        {
            Console.Error.WriteLine($"读图失败: {jobs[0].InPath}");
            return 3;
        }

        var config = new UndistortionConfig
        {
            MatrixDir = matrixDir,
            Width = probe.Width,
            Height = probe.Height,
            DeviceId = device,
        };

        using var undistorter = new Undistorter(config);
        Console.WriteLine($"[cfg ] in  = {rawDir}");
        Console.WriteLine($"[cfg ] out = {outDir}");
        Console.WriteLine($"[cfg ] {jobs.Count} 张 | 输出 <相对目录>\\<第{nameBracket}个中括号内容>{ext} | 递归={recursive} 续跑={skipExisting}");
        Console.WriteLine($"[init] {undistorter.Info}");

        using var dst = new Mat(config.Height, config.Width, MatType.CV_8UC1);
        // PNG 压缩级别只对 .png 有意义；给 BMP 传 PngCompression 会被 OpenCV 警告 "unsupported key"
        ImageEncodingParam[] encodeParams = ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
            ? new[] { new ImageEncodingParam(ImwriteFlags.PngCompression, pngLevel) }
            : Array.Empty<ImageEncodingParam>();

        var rows = new List<(string In, string Out, string Rel, double Ms, long Bytes)>(jobs.Count);
        int skipped = 0, failed = 0;
        long totalBytes = 0;
        var stopwatch = Stopwatch.StartNew();

        for (int i = 0; i < jobs.Count; i++)
        {
            (string inPath, string outPath, string rel) = jobs[i];

            if (skipExisting && File.Exists(outPath) && new FileInfo(outPath).Length > 0)
            {
                skipped++;
                Console.WriteLine($"[{i + 1,4}/{jobs.Count}] skip {rel} (已存在)");
                continue;
            }

            using Mat src = Cv2.ImRead(inPath, ImreadModes.Grayscale);
            if (src.Empty())
            {
                Console.Error.WriteLine($"[{i + 1,4}/{jobs.Count}] 读图失败: {inPath}");
                failed++;
                continue;
            }
            if (src.Width != config.Width || src.Height != config.Height)
            {
                Console.Error.WriteLine($"[{i + 1,4}/{jobs.Count}] 尺寸不符 {src.Width}x{src.Height}: {inPath}");
                failed++;
                continue;
            }

            undistorter.Process(src, dst);

            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            if (!Cv2.ImWrite(outPath, dst, encodeParams))
            {
                Console.Error.WriteLine($"[{i + 1,4}/{jobs.Count}] 写图失败: {outPath}");
                failed++;
                continue;
            }

            long bytes = new FileInfo(outPath).Length;
            totalBytes += bytes;
            rows.Add((inPath, outPath, rel, undistorter.LastTiming.TotalMs, bytes));
            Console.WriteLine($"[{i + 1,4}/{jobs.Count}] {rel} -> {Path.GetRelativePath(outDir, outPath)} " +
                              $"({bytes / 1024.0 / 1024.0:F1} MiB, {undistorter.LastTiming.TotalMs:F2} ms)");
        }

        stopwatch.Stop();

        // ---------------- 汇总 ----------------
        double meanMs = rows.Count > 0 ? rows.Average(r => r.Ms) : 0.0;
        Console.WriteLine();
        Console.WriteLine($"[done] 成功 {rows.Count} / 跳过 {skipped} / 失败 {failed} / 共 {jobs.Count}");
        Console.WriteLine($"[done] 墙钟 {stopwatch.Elapsed.TotalSeconds:F1} s | 单图 mean={meanMs:F2} ms " +
                          $"| 输出合计 {totalBytes / 1024.0 / 1024.0 / 1024.0:F2} GiB");
        if (fallbackNames > 0)
            Console.WriteLine($"[warn] {fallbackNames} 个文件名中括号不足 {nameBracket} 段，已回退为原文件名");

        if (jsonPath is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(jsonPath))!);
            var report = new
            {
                meta = new
                {
                    tool = "Undistortion.Tools/batch",
                    timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    config = config.ToString(),
                    raw_dir = rawDir,
                    out_dir = outDir,
                    pattern,
                    ext,
                    name_bracket = nameBracket,
                    recursive,
                    images = jobs.Count,
                    written = rows.Count,
                    skipped,
                    failed,
                    fallback_names = fallbackNames,
                    width = config.Width,
                    height = config.Height,
                    elapsed_s = Math.Round(stopwatch.Elapsed.TotalSeconds, 1),
                    mean_total_ms = Math.Round(meanMs, 3),
                    total_mib = Math.Round(totalBytes / 1024.0 / 1024.0, 1),
                },
                env = new
                {
                    gpu = undistorter.Info.GpuName,
                    sm_count = undistorter.Info.SmCount,
                    tensorrt = undistorter.Info.TensorRtVersion,
                    staging = undistorter.Info.PinnedStaging ? "pinned" : "pageable",
                    table_bytes = undistorter.Info.TableBytes,
                    device_bytes = undistorter.Info.DeviceBytes,
                    init_total_ms = Math.Round(undistorter.Info.InitTotalMs, 1),
                },
                images = rows.Select(r => new
                {
                    input = r.Rel,
                    output = Path.GetRelativePath(outDir, r.Out),
                    total_ms = Math.Round(r.Ms, 3),
                    bytes = r.Bytes,
                }),
            };

            File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }));
            Console.WriteLine($"[json] {jsonPath}");
        }

        return failed == 0 ? 0 : 4;
    }

    /// <summary>
    /// 取文件名第 <paramref name="index"/>（1 起）个中括号的内容；不足则回退为原文件名。
    /// </summary>
    /// <param name="stem">不含扩展名的文件名</param>
    /// <param name="index">第几个中括号（1 起）</param>
    /// <param name="parsed">true=按规则解析成功；false=中括号不足，走了回退</param>
    public static string ExtractBracketName(string stem, int index, out bool parsed)
    {
        MatchCollection matches = BracketRegex.Matches(stem);
        if (matches.Count >= index)
        {
            string value = matches[index - 1].Groups[1].Value.Trim();
            if (value.Length > 0 && IsValidFileName(value))
            {
                parsed = true;
                return value;
            }
        }
        parsed = false;
        return stem;
    }

    /// <summary>Windows 文件名合法性（非法字符 / 保留名 / 尾随点或空格）。</summary>
    private static bool IsValidFileName(string name)
    {
        if (name.Length == 0) return false;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        if (name.EndsWith('.') || name.EndsWith(' ')) return false;
        return true;
    }

    /// <summary>补上前导点；空串回退 .png。</summary>
    private static string NormalizeExt(string ext)
    {
        ext = ext.Trim();
        if (ext.Length == 0) return ".png";
        return ext.StartsWith('.') ? ext : "." + ext;
    }

    /// <summary>相对路径按 exe 目录解析（不看进程当前工作目录）。</summary>
    private static string ResolveFromExeDir(string path) =>
        Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));

    /// <summary>取 <paramref name="key"/> 后面的一个参数值。</summary>
    private static string? Arg(string[] argv, string key)
    {
        for (int i = 0; i < argv.Length - 1; i++)
            if (argv[i] == key) return argv[i + 1];
        return null;
    }

    /// <summary>是否存在开关型参数（不带值）。</summary>
    private static bool HasFlag(string[] argv, string key) =>
        argv.Any(a => a == key);
}
