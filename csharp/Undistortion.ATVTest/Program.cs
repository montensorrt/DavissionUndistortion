using System.Diagnostics;
using OpenCvSharp;
using Undistortion.Inference;

// ===================================================================
// Undistortion.ATVTest —— 批量去畸变（ATV 锡球 A8，100 张 5120×4096）
//
//   Undistortion.ATVTest --in  <输入目录>              （必填）
//                       --out <输出目录>              （必填，保持原文件名）
//                       [--matrix <矩阵目录>]         （默认 <exe>\botong25，可用绝对路径）
//                       [--device 0] [--ext .bmp] [--limit N]
//
//   一次初始化、循环 100 次 Process（每帧 ≈5 ms），输出同尺寸 uint8 BMP。
// ===================================================================

string? Arg(string[] argv, string key)
{
    for (int i = 0; i < argv.Length - 1; i++)
        if (argv[i] == key) return argv[i + 1];
    return null;
}

string ResolveFromExeDir(string path) =>
    Path.IsPathRooted(path) ? Path.GetFullPath(path)
                            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));

string? inDir = Arg(args, "--in");
string? outDir = Arg(args, "--out");
if (inDir is null || outDir is null)
{
    Console.WriteLine("用法: Undistortion.ATVTest --in <输入目录> --out <输出目录>");
    Console.WriteLine("      [--matrix <矩阵目录>] [--device 0] [--ext .bmp] [--limit N]");
    return 2;
}
if (!Directory.Exists(inDir))
{
    Console.Error.WriteLine($"输入目录不存在: {inDir}");
    return 2;
}

string matrixDir = ResolveFromExeDir(Arg(args, "--matrix")
    ?? @"E:\algrithm\project\botong\davissionNew\Algorithms\undistortion_standaloneV0\botong25");
if (!Directory.Exists(matrixDir))
{
    Console.Error.WriteLine($"矩阵目录不存在: {matrixDir}");
    return 2;
}

string ext = Arg(args, "--ext") ?? ".bmp";
int device = int.TryParse(Arg(args, "--device") ?? "0", out int dv) ? dv : 0;
int limit = int.TryParse(Arg(args, "--limit") ?? "0", out int lm) ? lm : 0;

var files = Directory.GetFiles(inDir, "*" + ext, SearchOption.TopDirectoryOnly)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                     .ToList();
if (limit > 0 && files.Count > limit) files = files.Take(limit).ToList();
if (files.Count == 0)
{
    Console.Error.WriteLine($"目录里没有 {ext} 文件: {inDir}");
    return 2;
}
Directory.CreateDirectory(outDir);

using Mat first = Cv2.ImRead(files[0], ImreadModes.Grayscale);
if (first.Empty())
{
    Console.Error.WriteLine($"读图失败: {files[0]}");
    return 3;
}
Console.WriteLine($"[in ] {files.Count} 张 {first.Width}x{first.Height} CV_8UC1  <- {inDir}");
Console.WriteLine($"[out] {outDir}");
Console.WriteLine($"[mtx] {matrixDir}");

var config = new UndistortionConfig
{
    MatrixDir = matrixDir,
    Width = first.Width,
    Height = first.Height,
    DeviceId = device,
};

var swInit = Stopwatch.StartNew();
using var undistorter = new Undistorter(config);
swInit.Stop();
Console.WriteLine($"[init] {swInit.Elapsed.TotalMilliseconds:F0} ms  {undistorter.Info}");

var swAll = Stopwatch.StartNew();
double sumMs = 0;
int done = 0;
foreach (string path in files)
{
    using Mat src = Cv2.ImRead(path, ImreadModes.Grayscale);
    if (src.Empty())
    {
        Console.Error.WriteLine($"读图失败: {path}");
        return 3;
    }
    using Mat dst = undistorter.Process(src);
    string outp = Path.Combine(outDir, Path.GetFileNameWithoutExtension(path) + ".bmp");
    if (!Cv2.ImWrite(outp, dst))
    {
        Console.Error.WriteLine($"写出失败: {outp}");
        return 4;
    }
    sumMs += undistorter.LastTiming.TotalMs;
    done++;
    if (done % 10 == 0 || done == files.Count)
        Console.WriteLine($"[{done,3}/{files.Count}] {Path.GetFileName(path)}  last={undistorter.LastTiming.TotalMs:F2} ms");
}
swAll.Stop();

double wall = swAll.Elapsed.TotalSeconds;
Console.WriteLine($"[done] {done} 张  墙钟 {wall:F2} s  平均 {wall * 1000.0 / done:F2} ms/张（GPU 段均值 {sumMs / done:F2} ms）");
Console.WriteLine($"[out ] {outDir}  (BMP 5120x4096)");
return 0;
