using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Undistortion.Contracts;
using Undistortion.Pipe;

namespace Undistortion.GUI.Pages;

internal sealed class BatchPage : UserControl
{
    private readonly UndistortionWorkspaceControl _owner;
    private readonly TextBox _recipePath = new();
    private readonly Button _loadRecipeButton = new() { Content = "加载配方" };
    private readonly TextBlock _recipeSummary = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new System.Windows.Media.FontFamily("Consolas") };
    private readonly TextBox _imagesRoot = new();
    private readonly TextBox _outputRoot = new();
    private readonly TextBox _referenceRoot = new();
    private readonly RadioButton _strict = new() { Content = "严格逐像素一致", IsChecked = true, Margin = new Thickness(0, 0, 16, 0) };
    private readonly RadioButton _legacy = new() { Content = "V1 历史容差（整批）" };
    private readonly StackPanel _inputsPanel = new();
    private readonly Button _precheckButton = new() { Content = "预检" };
    private readonly Button _runButton = new() { Content = "执行测试", Margin = new Thickness(8, 0, 8, 0) };
    private readonly Button _cancelButton = new() { Content = "取消", IsEnabled = false };
    private readonly TextBlock _resultSummary = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new System.Windows.Media.FontFamily("Consolas") };
    private readonly TextBlock _tempText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly DataGrid _grid = new()
    {
        AutoGenerateColumns = false,
        IsReadOnly = true,
        CanUserAddRows = false,
        CanUserDeleteRows = false,
        HeadersVisibility = DataGridHeadersVisibility.Column,
        MinHeight = 220,
        MaxHeight = 360,
    };
    private readonly Button _openOutputButton = new() { Content = "打开输出目录", IsEnabled = false };
    private CancellationTokenSource? _cts;
    private bool _settingPath;
    private bool _busy;

    public BatchPage(UndistortionWorkspaceControl owner)
    {
        _owner = owner;
        var root = new StackPanel { Margin = new Thickness(14) };

        var recipeBox = new GroupBox { Header = "① 冻结配方（只读）" };
        var recipePanel = new StackPanel { Margin = new Thickness(10) };
        recipePanel.Children.Add(new TextBlock { Text = "批量页只加载 .bin 冻结配方，不读取当前草稿。" });
        var recipeRow = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        recipeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        recipeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        recipeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        recipeRow.Children.Add(_recipePath);
        var browseRecipe = new Button { Content = "浏览…", Margin = new Thickness(6, 0, 0, 0) };
        Grid.SetColumn(browseRecipe, 1);
        recipeRow.Children.Add(browseRecipe);
        _loadRecipeButton.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(_loadRecipeButton, 2);
        recipeRow.Children.Add(_loadRecipeButton);
        recipePanel.Children.Add(recipeRow);
        recipePanel.Children.Add(_recipeSummary);
        recipeBox.Content = recipePanel;
        root.Children.Add(recipeBox);

        var inputBox = new GroupBox { Header = "② 测试输入与输出", Margin = new Thickness(0, 12, 0, 0) };
        _inputsPanel.Margin = new Thickness(10);
        _inputsPanel.Children.Add(new TextBlock { Text = "图像根目录（递归、保持相对目录与原文件名）" });
        _inputsPanel.Children.Add(PathRow(_imagesRoot, "选择图像根目录"));
        _inputsPanel.Children.Add(new TextBlock { Text = "输出目录（必填；结果图和报告持久化）", Margin = new Thickness(0, 6, 0, 0) });
        _inputsPanel.Children.Add(PathRow(_outputRoot, "选择输出目录"));
        _inputsPanel.Children.Add(new TextBlock { Text = "参考目录（可选；填写后启用参考比对）", Margin = new Thickness(0, 6, 0, 0) });
        _inputsPanel.Children.Add(PathRow(_referenceRoot, "选择参考目录"));
        var profiles = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 6) };
        profiles.Children.Add(_strict);
        profiles.Children.Add(_legacy);
        _inputsPanel.Children.Add(profiles);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(_precheckButton);
        buttons.Children.Add(_runButton);
        buttons.Children.Add(_cancelButton);
        _inputsPanel.Children.Add(buttons);
        _inputsPanel.Children.Add(new TextBlock
        {
            Text = "参考目录不填时只批处理不判定 PASS/FAIL；参考缺失会记为比对失败。",
            Foreground = System.Windows.Media.Brushes.Gray,
            Margin = new Thickness(0, 4, 0, 0),
        });
        inputBox.Content = _inputsPanel;
        root.Children.Add(inputBox);

        var resultBox = new GroupBox { Header = "③ 结果", Margin = new Thickness(0, 12, 0, 0) };
        var resultPanel = new StackPanel { Margin = new Thickness(10) };
        resultPanel.Children.Add(_resultSummary);
        resultPanel.Children.Add(_grid);
        resultPanel.Children.Add(_tempText);
        resultPanel.Children.Add(_openOutputButton);
        resultBox.Content = resultPanel;
        root.Children.Add(resultBox);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };

        AddColumn("相对路径", nameof(UndistortionBatchRow.RelativePath), 200);
        AddColumn("处理", nameof(UndistortionBatchRow.StatusText), 55);
        AddColumn("差异像素", nameof(UndistortionBatchRow.DiffPixels), 80);
        AddColumn("max|d|", nameof(UndistortionBatchRow.MaxAbsDiff), 60);
        AddColumn("≥2", nameof(UndistortionBatchRow.CountGe2), 60);
        AddColumn("PSNR", nameof(UndistortionBatchRow.PsnrDb), 70);
        AddColumn("耗时ms", nameof(UndistortionBatchRow.TotalMs), 80);
        AddColumn("参考", nameof(UndistortionBatchRow.ReferenceStatus), 80);
        AddColumn("错误", nameof(UndistortionBatchRow.Error), 220);

        browseRecipe.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Filter = "UndistortionV2 配方 (*.bin)|*.bin" };
            if (dlg.ShowDialog(Window.GetWindow(this)) == true) _recipePath.Text = dlg.FileName;
        };
        _loadRecipeButton.Click += async (_, _) => await LoadRecipeAsync();
        _recipePath.TextChanged += (_, _) =>
        {
            if (_settingPath) return;
            UndistortionSession s = _owner.Session;
            if (s.LoadedRecipePath is not null && !PathsEqual(_recipePath.Text, s.LoadedRecipePath))
                s.UnloadForRun();
        };
        _precheckButton.Click += (_, _) => Precheck();
        _runButton.Click += async (_, _) => await RunAsync();
        _cancelButton.Click += (_, _) =>
        {
            _cts?.Cancel();
            _owner.SetStatus("正在取消：当前图像完成后停止");
            _owner.Log("[batch] 用户请求取消");
        };
        _openOutputButton.Click += (_, _) => OpenOutput();
        _owner.Session.LoadedRecipeChanged += (_, _) => RefreshLoaded(clearResults: true);
        Loaded += (_, _) => RefreshLoaded(clearResults: false);
    }

    private UIElement PathRow(TextBox box, string title)
    {
        var row = new Grid { Margin = new Thickness(0, 3, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(box);
        var browse = new Button { Content = "浏览…", Margin = new Thickness(6, 0, 0, 0) };
        browse.Click += (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = title };
            if (dlg.ShowDialog(Window.GetWindow(this)) == true) box.Text = dlg.FolderName;
        };
        Grid.SetColumn(browse, 1);
        row.Children.Add(browse);
        return row;
    }

    private void AddColumn(string header, string path, double width)
    {
        _grid.Columns.Add(new DataGridTextColumn
        {
            Header = header,
            Binding = new System.Windows.Data.Binding(path),
            Width = width,
        });
    }

    public void ApplyState(UndistortionUiState state)
    {
        _settingPath = true;
        _recipePath.Text = state.LastBatchRecipePath ?? "";
        _imagesRoot.Text = state.LastBatchImagesRoot ?? "";
        _outputRoot.Text = state.LastBatchOutputRoot ?? "";
        _referenceRoot.Text = state.LastBatchReferenceRoot ?? "";
        _strict.IsChecked = !string.Equals(state.LastVerifyProfile, "legacy", StringComparison.OrdinalIgnoreCase);
        _legacy.IsChecked = !_strict.IsChecked;
        _settingPath = false;
    }

    public void CaptureState(UndistortionUiState state)
    {
        state.LastBatchRecipePath = _recipePath.Text;
        state.LastBatchImagesRoot = _imagesRoot.Text;
        state.LastBatchOutputRoot = _outputRoot.Text;
        state.LastBatchReferenceRoot = _referenceRoot.Text;
        state.LastVerifyProfile = _legacy.IsChecked == true ? "legacy" : "strict";
    }

    private void RefreshLoaded(bool clearResults)
    {
        UndistortionSession s = _owner.Session;
        if (s.LoadedRecipe is null)
        {
            _recipeSummary.Text = "未加载批量配方。批量只使用 .bin 冻结快照，不读取当前草稿。";
            _precheckButton.IsEnabled = false;
            _runButton.IsEnabled = false;
        }
        else
        {
            _recipeSummary.Text = UiFormat.Recipe(s.LoadedRecipe, s.LoadedReadiness, s.LoadedRecipePath, s.LoadedRecipeHash);
            _precheckButton.IsEnabled = !_busy;
            _runButton.IsEnabled = !_busy;
        }
        if (clearResults)
        {
            _grid.ItemsSource = null;
            _resultSummary.Text = "";
            _tempText.Text = "";
            _openOutputButton.IsEnabled = false;
        }
    }

    private async Task LoadRecipeAsync()
    {
        if (_busy) return;
        string path = _recipePath.Text.Trim();
        if (path.Length == 0) { _owner.SetStatus("请先选择冻结配方 .bin"); return; }
        _loadRecipeButton.IsEnabled = false;
        try
        {
            string full = Path.GetFullPath(path);
            _owner.Log("[batch] 加载只读配方: " + full);
            UndistortionLoadedRecipe loaded = await Task.Run(() => UndistortionRecipeCodec.LoadWithHash(full));
            _settingPath = true;
            _recipePath.Text = full;
            _settingPath = false;
            _owner.Session.ReplaceLoadedRecipe(loaded.Recipe, full, loaded.FileSha256);
            _owner.UiState.LastBatchRecipePath = full;
            _owner.SetStatus("批量配方已加载（只读）");
        }
        catch (Exception ex)
        {
            _resultSummary.Text = "加载失败: " + ex.Message;
            _owner.SetStatus("批量配方加载失败: " + ex.Message);
            _owner.Log("[batch] 加载配方失败: " + ex.Message);
        }
        finally
        {
            _loadRecipeButton.IsEnabled = true;
            UpdateActionButtons();
        }
    }

    private void Precheck()
    {
        UndistortionSession s = _owner.Session;
        if (s.LoadedRecipe is null) { _owner.SetStatus("请先加载批量配方"); return; }
        UndistortionBatchJob job = BuildJob();
        UndistortionPreflightResult pre = _owner.Pipe.PrecheckBatch(s.LoadedRecipe, job);
        _resultSummary.Text =
            $"预检: {(pre.Ok ? "通过" : "未通过")}，图像 {pre.ImageCount} 张，参考缺失 {pre.ReferenceMissing} 张" +
            (pre.Issues.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, pre.Issues.Select(x => " - " + x)) : "");
        foreach (string issue in pre.Issues) _owner.Log("[batch] 预检: " + issue);
        _owner.SetStatus(pre.Ok ? $"预检通过：{pre.ImageCount} 张" : "批量预检未通过");
    }

    private async Task RunAsync()
    {
        if (_busy) return;
        UndistortionSession s = _owner.Session;
        if (s.LoadedRecipe is null) { _owner.SetStatus("请先加载冻结配方"); return; }
        UndistortionBatchJob job = BuildJob();
        UndistortionPreflightResult pre = _owner.Pipe.PrecheckBatch(s.LoadedRecipe, job);
        if (!pre.Ok)
        {
            _resultSummary.Text = "预检未通过:\n" + string.Join("\n", pre.Issues);
            foreach (string issue in pre.Issues) _owner.Log("[batch] 预检: " + issue);
            return;
        }
        if (pre.ReferenceMissing > 0)
            _owner.Log($"[batch] 参考目录缺少 {pre.ReferenceMissing} 张图；相关图像将比对失败");

        string output = job.OutputRoot;
        if (!string.IsNullOrWhiteSpace(output) && Directory.Exists(output) &&
            Directory.EnumerateFileSystemEntries(output).Any())
        {
            var answer = MessageBox.Show(Window.GetWindow(this),
                $"输出目录已包含文件，是否继续并覆盖同名结果？\n{Path.GetFullPath(output)}",
                "批量测试", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
        }

        _busy = true;
        SetBusy(true);
        _cts = new CancellationTokenSource();
        _owner.Log("[batch] 开始执行");
        try
        {
            var progress = new Progress<UndistortionProgress>(p =>
            {
                _owner.SetStatus($"批量: {p.Stage} {p.Completed}/{p.Total}");
                _owner.SetProgress(p.Total > 0 ? (double)p.Completed / p.Total : null);
            });
            UndistortionBatchReport report = await _owner.Pipe.RunBatchAsync(
                s.LoadedRecipe, job, progress, msg => _owner.Log(msg), _cts.Token);
            _grid.ItemsSource = report.Images;
            string verdict;
            if (report.Summary.Verify is null)
                verdict = report.Summary.ProcessingFailed == 0
                    ? "执行完成（未启用参考比对，无 PASS/FAIL）"
                    : "执行完成，但有处理失败行";
            else
            {
                UndistortionBatchVerifySummary v = report.Summary.Verify;
                verdict = $"整批评定: {(v.Passed ? "PASS" : "FAIL")}（{v.Profile}，比对 {v.ImagesCompared} 张，参考失败 {v.ReferenceMissing}，" +
                          $"差异 {v.DiffPixels}/{v.PixelTotal}，max={v.MaxAbsDiff}，≥2={v.CountGe2}，" +
                          $"PSNR={(v.PsnrMinDb is null ? "∞" : v.PsnrMinDb.Value.ToString("F2"))}）";
            }
            _resultSummary.Text =
                $"总数 {report.Summary.Total}，成功处理 {report.Summary.Total - report.Summary.ProcessingFailed}，处理失败 {report.Summary.ProcessingFailed}，" +
                $"平均 {report.Summary.MeanTotalMs:F2} ms{Environment.NewLine}{verdict}{Environment.NewLine}" +
                $"引擎: 第一张图{(report.EngineReusedAtFirstImage ? "直接复用共享常驻实例" : "新建（本次无预热实例）")}；" +
                $"create={report.EngineCreateCount}，reuse={report.EngineReuseCount}；" +
                $"表资产 {(report.TableAssetCacheHit ? "缓存命中" : "本次建立")}（hit={report.TableAssetHitCount}，miss={report.TableAssetMissCount}）";
            _tempText.Text = report.TempDirectory is null
                ? "成功执行：本次 tmp 运行目录已清理（参考比对 FAIL 不等同于执行失败）。"
                : "失败现场保留: " + report.TempDirectory;
            _openOutputButton.IsEnabled = Directory.Exists(output);
            _owner.SetStatus(verdict);
            _owner.Log("[batch] " + verdict);
            _owner.Log($"[batch] 引擎复用: firstReuse={report.EngineReusedAtFirstImage} create={report.EngineCreateCount} " +
                       $"reuse={report.EngineReuseCount} tableHit={report.TableAssetCacheHit}");
            _owner.Log("[batch] 报告: " + report.JsonPath);
        }
        catch (Exception ex)
        {
            _resultSummary.Text = "批量执行失败: " + ex.Message;
            _owner.SetStatus("批量执行失败");
            _owner.Log("[batch] 执行失败: " + ex.Message);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _busy = false;
            SetBusy(false);
            _owner.SetProgress(null);
            RefreshLoaded(clearResults: false);
        }
    }

    private UndistortionBatchJob BuildJob()
    {
        UndistortionSession s = _owner.Session;
        return new UndistortionBatchJob(
            _imagesRoot.Text.Trim(),
            _outputRoot.Text.Trim(),
            string.IsNullOrWhiteSpace(_referenceRoot.Text) ? null : _referenceRoot.Text.Trim(),
            _legacy.IsChecked == true ? VerifyProfile.LegacyTolerance : VerifyProfile.Strict,
            s.LoadedRecipePath,
            s.LoadedRecipeHash);
    }

    private void SetBusy(bool busy)
    {
        _recipePath.IsEnabled = !busy;
        _loadRecipeButton.IsEnabled = !busy;
        _imagesRoot.IsEnabled = !busy;
        _outputRoot.IsEnabled = !busy;
        _referenceRoot.IsEnabled = !busy;
        _strict.IsEnabled = !busy;
        _legacy.IsEnabled = !busy;
        _cancelButton.IsEnabled = busy;
        if (busy)
        {
            _precheckButton.IsEnabled = false;
            _runButton.IsEnabled = false;
        }
    }

    private void UpdateActionButtons()
    {
        bool loaded = _owner.Session.LoadedRecipe is not null && !_busy;
        _precheckButton.IsEnabled = loaded;
        _runButton.IsEnabled = loaded;
    }

    private static bool PathsEqual(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    private void OpenOutput()
    {
        string output = _outputRoot.Text.Trim();
        if (output.Length == 0 || !Directory.Exists(output)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", Path.GetFullPath(output)) { UseShellExecute = true }); }
        catch (Exception ex) { _owner.Log("[batch] 打开输出目录失败: " + ex.Message); }
    }
}
