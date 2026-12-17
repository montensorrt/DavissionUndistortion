using System.Text;
using System.Text.Json;

namespace Undistortion.Pipe;

/// <summary>一次运行对应的 data/tmp/runs/&lt;id&gt; 目录；成功删除、失败保留。</summary>
internal sealed class UndistortionTempRun
{
    private readonly List<string> _logs = [];
    private bool _completed;

    public string RunId { get; }
    public string Directory { get; }
    public string Operation { get; }
    public string TableSha256 { get; }
    public string? RecipeFileSha256 { get; }
    public string? RecipePath { get; }
    public string? Input { get; }

    public UndistortionTempRun(string tempRoot, string operation, string tableSha256, string? input,
                               string? recipeFileSha256 = null, string? recipePath = null)
    {
        Operation = operation;
        TableSha256 = tableSha256;
        RecipeFileSha256 = recipeFileSha256;
        RecipePath = recipePath;
        Input = input;
        RunId = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6];
        Directory = Path.Combine(tempRoot, "runs", RunId);
        System.IO.Directory.CreateDirectory(Directory);
        WriteRunJson("running", null);
    }

    public void Log(string line)
    {
        _logs.Add(line);
    }

    public void Complete(bool success, string? error, Action<string>? log = null)
    {
        if (_completed) return;
        _completed = true;
        try
        {
            File.WriteAllLines(Path.Combine(Directory, "logs.txt"), _logs, Encoding.UTF8);
            WriteRunJson(success ? "success" : "failed", error);
            if (success)
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
        }
        catch (Exception ex)
        {
            log?.Invoke("[tmp] 运行目录收尾失败: " + ex.Message);
        }
    }

    private void WriteRunJson(string outcome, string? error)
    {
        var doc = new
        {
            runId = RunId,
            operation = Operation,
            tableSha256 = TableSha256,
            recipeFileSha256 = RecipeFileSha256,
            recipePath = RecipePath,
            input = Input,
            outcome,
            finishedAt = outcome == "running" ? null : DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            error,
        };
        File.WriteAllText(Path.Combine(Directory, "run.json"),
            JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }),
            Encoding.UTF8);
    }
}

public static class UndistortionTemp
{
    public static string ResolveRoot(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured);
        return Path.Combine(AppContext.BaseDirectory, "data", "tmp");
    }

    public static int CleanupExpired(string tempRoot, int retentionDays, Action<string>? log = null)
    {
        if (retentionDays <= 0) return 0;
        string runs = Path.Combine(ResolveRoot(tempRoot), "runs");
        if (!System.IO.Directory.Exists(runs)) return 0;
        DateTime cutoff = DateTime.Now.AddDays(-retentionDays);
        int removed = 0;
        foreach (string dir in System.IO.Directory.EnumerateDirectories(runs))
        {
            try
            {
                if (!File.Exists(Path.Combine(dir, "run.json"))) continue;
                if (System.IO.Directory.GetCreationTime(dir) > cutoff) continue;
                System.IO.Directory.Delete(dir, recursive: true);
                removed++;
            }
            catch (Exception ex)
            {
                log?.Invoke($"[tmp] 清理旧运行目录失败 {Path.GetFileName(dir)}: {ex.Message}");
            }
        }
        return removed;
    }

    public static int ClearRuns(string tempRoot, Action<string>? log = null)
    {
        string runs = Path.Combine(ResolveRoot(tempRoot), "runs");
        if (!System.IO.Directory.Exists(runs)) return 0;
        int removed = 0;
        foreach (string dir in System.IO.Directory.EnumerateDirectories(runs))
        {
            try
            {
                if (!File.Exists(Path.Combine(dir, "run.json"))) continue;
                System.IO.Directory.Delete(dir, recursive: true);
                removed++;
            }
            catch (Exception ex)
            {
                log?.Invoke($"[tmp] 清理运行目录失败 {Path.GetFileName(dir)}: {ex.Message}");
            }
        }
        return removed;
    }
}
