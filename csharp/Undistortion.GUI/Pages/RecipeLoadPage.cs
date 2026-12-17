using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Undistortion.Contracts;

namespace Undistortion.GUI.Pages;

internal sealed class RecipeLoadPage : UserControl
{
    private readonly UndistortionWorkspaceControl _owner;
    private readonly TextBox _binPath = new();
    private readonly TextBox _matrixDir = new();
    private readonly TextBox _width = new() { Width = 80 };
    private readonly TextBox _height = new() { Width = 80 };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new System.Windows.Media.FontFamily("Consolas") };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _loadButton = new() { Content = "加载到草稿" };
    private readonly Button _buildButton = new() { Content = "构建紧凑表并载入草稿" };

    public RecipeLoadPage(UndistortionWorkspaceControl owner)
    {
        _owner = owner;
        var root = new StackPanel { Margin = new Thickness(14) };

        var binBox = new GroupBox { Header = "① 从配方 .bin 加载" };
        var binPanel = new StackPanel { Margin = new Thickness(10) };
        binPanel.Children.Add(new TextBlock { Text = "选择 UDR2 配方，后台解析并把草稿放入 Session（不初始化 TRT）。" });
        var binRow = new Grid { Margin = new Thickness(0, 6, 0, 4) };
        binRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        binRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        binRow.Children.Add(_binPath);
        var browse = new Button { Content = "浏览…", Margin = new Thickness(6, 0, 0, 0) };
        Grid.SetColumn(browse, 1);
        binRow.Children.Add(browse);
        binPanel.Children.Add(binRow);
        binPanel.Children.Add(_loadButton);
        binBox.Content = binPanel;
        root.Children.Add(binBox);

        var dirBox = new GroupBox { Header = "② 从矩阵目录新建配方", Margin = new Thickness(0, 12, 0, 0) };
        var dirPanel = new StackPanel { Margin = new Thickness(10) };
        dirPanel.Children.Add(new TextBlock { Text = "需要 U_1..U_4 / V_1..V_4 / A1..A4 共 12 个原始矩阵；宽高由用户填写并校验。" });
        var dirRow = new Grid { Margin = new Thickness(0, 6, 0, 4) };
        dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dirRow.Children.Add(_matrixDir);
        var browseDir = new Button { Content = "浏览…", Margin = new Thickness(6, 0, 0, 0) };
        Grid.SetColumn(browseDir, 1);
        dirRow.Children.Add(browseDir);
        dirPanel.Children.Add(dirRow);
        var dims = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        dims.Children.Add(new TextBlock { Text = "宽 ", VerticalAlignment = VerticalAlignment.Center });
        dims.Children.Add(_width);
        dims.Children.Add(new TextBlock { Text = "  高 ", VerticalAlignment = VerticalAlignment.Center });
        dims.Children.Add(_height);
        dirPanel.Children.Add(dims);
        dirPanel.Children.Add(_buildButton);
        dirBox.Content = dirPanel;
        root.Children.Add(dirBox);

        var summaryBox = new GroupBox { Header = "当前草稿摘要", Margin = new Thickness(0, 12, 0, 0) };
        var summaryPanel = new StackPanel { Margin = new Thickness(10) };
        summaryPanel.Children.Add(_summary);
        summaryPanel.Children.Add(_status);
        summaryBox.Content = summaryPanel;
        root.Children.Add(summaryBox);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };

        browse.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Filter = "UndistortionV2 配方 (*.bin)|*.bin|所有文件 (*.*)|*.*" };
            if (dlg.ShowDialog(Window.GetWindow(this)) == true) _binPath.Text = dlg.FileName;
        };
        browseDir.Click += (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = "选择包含 12 个去畸变矩阵的目录" };
            if (dlg.ShowDialog(Window.GetWindow(this)) == true) _matrixDir.Text = dlg.FolderName;
        };
        _loadButton.Click += async (_, _) => await LoadBinAsync();
        _buildButton.Click += async (_, _) => await BuildFromDirectoryAsync();
        _owner.Session.DraftLoaded += (_, _) => RefreshSummary();
        _owner.Session.Changed += (_, _) => RefreshSummary();
        Loaded += (_, _) => RefreshSummary();
    }

    public void ApplyState(UndistortionUiState state)
    {
        _binPath.Text = state.LastRecipePath ?? "";
        _matrixDir.Text = state.LastMatrixDirectory ?? "";
        _width.Text = state.LastImportWidth > 0 ? state.LastImportWidth.ToString() : "5120";
        _height.Text = state.LastImportHeight > 0 ? state.LastImportHeight.ToString() : "4096";
    }

    public void CaptureState(UndistortionUiState state)
    {
        state.LastRecipePath = _binPath.Text;
        state.LastMatrixDirectory = _matrixDir.Text;
        if (int.TryParse(_width.Text, out int w) && w > 0) state.LastImportWidth = w;
        if (int.TryParse(_height.Text, out int h) && h > 0) state.LastImportHeight = h;
    }

    private async Task LoadBinAsync()
    {
        string path = _binPath.Text.Trim();
        if (path.Length == 0) { SetStatus("请先选择配方路径。"); return; }
        SetBusy(true);
        try
        {
            string full = Path.GetFullPath(path);
            UndistortionLoadedRecipe loaded = await Task.Run(() => UndistortionRecipeCodec.LoadWithHash(full));
            _owner.Session.ReplaceDraft(loaded.Recipe, full, loaded.FileSha256);
            _owner.UiState.LastRecipePath = full;
            _owner.Log($"[recipe] 已载入草稿: {full}，表 {loaded.Recipe.Calibration.TableBytes / 1048576.0:F1} MiB");
            _owner.SetStatus("配方已加载到草稿（未写盘）");
            SetStatus("配方已载入草稿。尚未自动导出；请检查摘要后到“去畸变调试”页。");
        }
        catch (Exception ex)
        {
            SetStatus("加载失败: " + ex.Message);
            _owner.Log("[recipe] 加载失败: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task BuildFromDirectoryAsync()
    {
        string dir = _matrixDir.Text.Trim();
        if (dir.Length == 0) { SetStatus("请先选择矩阵目录。"); return; }
        if (!int.TryParse(_width.Text, out int width) || width <= 0 ||
            !int.TryParse(_height.Text, out int height) || height <= 0)
        {
            SetStatus("宽高必须为正整数。");
            return;
        }
        SetBusy(true);
        try
        {
            _owner.Log($"[recipe] 开始从矩阵目录建表: {dir}，{width}×{height}");
            UndistortionRecipe recipe = await _owner.Pipe.BuildRecipeFromMatrixDirectoryAsync(
                Path.GetFullPath(dir), width, height, msg => _owner.Log(msg));
            _owner.Session.ReplaceDraft(recipe);
            _owner.UiState.LastMatrixDirectory = Path.GetFullPath(dir);
            _owner.UiState.LastImportWidth = width;
            _owner.UiState.LastImportHeight = height;
            _owner.Log($"[recipe] 已生成配方草稿（未保存），表 SHA={recipe.Calibration.TableSha256[..16]}…");
            _owner.SetStatus("紧凑表构建完成，已载入草稿（未写盘）");
            SetStatus("紧凑表构建完成。设备号默认为 0，可在调试页修改；导出前不会写盘。");
        }
        catch (Exception ex)
        {
            SetStatus("构建失败: " + ex.Message);
            _owner.Log("[recipe] 构建失败: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void RefreshSummary()
    {
        UndistortionSession s = _owner.Session;
        _summary.Text = UiFormat.Recipe(s.Draft, s.Readiness, s.DraftSourcePath, s.DraftSourceHash);
    }

    private void SetBusy(bool busy)
    {
        _loadButton.IsEnabled = !busy;
        _buildButton.IsEnabled = !busy;
        _binPath.IsEnabled = !busy;
        _matrixDir.IsEnabled = !busy;
        _width.IsEnabled = !busy;
        _height.IsEnabled = !busy;
    }

    private void SetStatus(string message)
    {
        _status.Text = message;
        if (!string.IsNullOrWhiteSpace(message)) _owner.SetStatus(message);
    }
}
