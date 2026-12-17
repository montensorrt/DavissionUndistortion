namespace Undistortion.Contracts;

/// <summary>实例化工作状态：配方草稿、批量冻结快照、就绪度和事件。</summary>
public sealed class UndistortionSession
{
    private UndistortionReadiness _draftReadiness = new() { Missing = ["缺少紧凑表"] };
    private UndistortionReadiness? _loadedReadiness;

    public UndistortionSession()
    {
        _draftReadiness = UndistortionRecipeValidator.GetReadiness(Draft);
    }

    public UndistortionRecipe Draft { get; private set; } = new();
    public UndistortionRecipe? LoadedRecipe { get; private set; }
    public string? LoadedRecipePath { get; private set; }
    public string? LoadedRecipeHash { get; private set; }
    public string? DraftSourcePath { get; private set; }
    public string? DraftSourceHash { get; private set; }

    public event EventHandler? Changed;
    public event EventHandler? DraftLoaded;
    public event EventHandler? LoadedRecipeChanged;

    /// <summary>草稿就绪度，在替换草稿时计算并缓存，避免 UI Changed 事件反复做表 SHA/索引扫描。</summary>
    public UndistortionReadiness Readiness => _draftReadiness;

    /// <summary>批量冻结配方的就绪度；未加载时为 null。</summary>
    public UndistortionReadiness? LoadedReadiness => _loadedReadiness;

    public void ReplaceDraft(UndistortionRecipe recipe, string? sourcePath = null, string? sourceHash = null)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        UndistortionValidationResult v = UndistortionRecipeValidator.Validate(recipe);
        if (!v.Ok) throw new InvalidOperationException(v.ToMessage("配方草稿未就绪"));
        Draft = recipe;
        DraftSourcePath = sourcePath;
        DraftSourceHash = sourceHash;
        _draftReadiness = ToReadiness(v);
        DraftLoaded?.Invoke(this, EventArgs.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static UndistortionReadiness ToReadiness(UndistortionValidationResult v) => new()
    {
        TableReady = v.Ok,
        DebugReady = v.Ok,
        ExportReady = v.Ok,
        Missing = v.Issues,
    };

    /// <summary>同步便捷入口：供无 UI/测试；UI 页面使用“后台 Codec 解析 + UI 线程 ReplaceDraft”。</summary>
    public UndistortionRecipe LoadIntoDraft(string path)
    {
        UndistortionLoadedRecipe loaded = UndistortionRecipeCodec.LoadWithHash(path);
        ReplaceDraft(loaded.Recipe, Path.GetFullPath(path), loaded.FileSha256);
        return loaded.Recipe;
    }

    public void CommitDeviceId(int deviceId)
    {
        if (deviceId < 0) throw new ArgumentOutOfRangeException(nameof(deviceId), "DeviceId 不能为负");
        if (Draft.Run.DeviceId == deviceId) return;
        Draft.Run.DeviceId = deviceId;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void CommitMeta(string productModel, string notes)
    {
        productModel ??= "";
        notes ??= "";
        if (Draft.Meta.ProductModel == productModel && Draft.Meta.Notes == notes) return;
        Draft.Meta.ProductModel = productModel;
        Draft.Meta.Notes = notes;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public UndistortionExportResult Export(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            throw new ArgumentException("配方保存路径为空", nameof(fullPath));
        fullPath = Path.GetFullPath(fullPath);
        if (!fullPath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) fullPath += ".bin";

        UndistortionRecipeValidator.ThrowIfInvalid(Draft, "配方未就绪，拒绝导出");
        Draft.Meta.Schema = UndistortionRecipe.CurrentSchema;
        Draft.Meta.SchemaVersion = UndistortionRecipe.CurrentSchemaVersion;
        Draft.Meta.ToolVersion = "v2";
        Draft.Meta.CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        Draft.Meta.RecipeId = Path.GetFileNameWithoutExtension(fullPath);

        string hash = UndistortionRecipeCodec.Save(Draft, fullPath);
        DraftSourcePath = fullPath;
        DraftSourceHash = hash;
        return new UndistortionExportResult(fullPath, hash, Draft);
    }

    public void ReplaceLoadedRecipe(UndistortionRecipe recipe, string path, string hashHex)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        UndistortionValidationResult v = UndistortionRecipeValidator.Validate(recipe);
        if (!v.Ok) throw new InvalidOperationException(v.ToMessage("批量配方未就绪"));
        LoadedRecipe = recipe;
        LoadedRecipePath = Path.GetFullPath(path);
        LoadedRecipeHash = hashHex;
        _loadedReadiness = ToReadiness(v);
        LoadedRecipeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>同步便捷入口：供无 UI/测试；UI 批量页使用“后台 Codec 解析 + UI 线程 ReplaceLoadedRecipe”。</summary>
    public UndistortionRecipe LoadForRun(string path)
    {
        UndistortionLoadedRecipe loaded = UndistortionRecipeCodec.LoadWithHash(path);
        ReplaceLoadedRecipe(loaded.Recipe, path, loaded.FileSha256);
        return loaded.Recipe;
    }

    public void UnloadForRun()
    {
        bool had = LoadedRecipe is not null || LoadedRecipePath is not null || LoadedRecipeHash is not null;
        LoadedRecipe = null;
        LoadedRecipePath = null;
        LoadedRecipeHash = null;
        _loadedReadiness = null;
        if (had) LoadedRecipeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Reset()
    {
        Draft = new UndistortionRecipe();
        DraftSourcePath = null;
        DraftSourceHash = null;
        _draftReadiness = UndistortionRecipeValidator.GetReadiness(Draft);
        UnloadForRun();
        DraftLoaded?.Invoke(this, EventArgs.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Summary()
    {
        string branch = LoadedRecipe is null
            ? "批量: -"
            : $"批量: {LoadedReadiness?.Summary()}";
        return $"{Readiness.Summary()} · {branch}";
    }
}
