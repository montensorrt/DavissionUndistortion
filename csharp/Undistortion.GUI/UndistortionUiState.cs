using System.Text;
using System.Text.Json;

namespace Undistortion.GUI;

/// <summary>仅 UI 状态；不保存草稿、表、DeviceId 或批量冻结配方。</summary>
public sealed class UndistortionUiState
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public int WindowWidth { get; set; } = 1480;
    public int WindowHeight { get; set; } = 940;
    public int SelectedTab { get; set; }
    public bool LogVisible { get; set; } = true;
    public string LastRecipePath { get; set; } = "";
    public string LastMatrixDirectory { get; set; } = "";
    public int LastImportWidth { get; set; } = 5120;
    public int LastImportHeight { get; set; } = 4096;
    public string LastImagePath { get; set; } = "";
    public string LastExportPath { get; set; } = "";
    public string LastBatchRecipePath { get; set; } = "";
    public string LastBatchImagesRoot { get; set; } = "";
    public string LastBatchOutputRoot { get; set; } = "";
    public string LastBatchReferenceRoot { get; set; } = "";
    public string LastVerifyProfile { get; set; } = "strict";

    public static UndistortionUiState Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new UndistortionUiState();
            string json = File.ReadAllText(path, Encoding.UTF8);
            // Save 使用 camelCase；读取必须使用同一命名策略，否则所有字段都会落回默认值。
            return JsonSerializer.Deserialize<UndistortionUiState>(json, JsonOptions) ?? new UndistortionUiState();
        }
        catch
        {
            return new UndistortionUiState();
        }
    }

    public void Save(string path)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }
}
