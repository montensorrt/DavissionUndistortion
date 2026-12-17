using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Undistortion.Contracts;

namespace Undistortion.GUI.Pages;

internal sealed class ExportPage : UserControl
{
    private readonly UndistortionWorkspaceControl _owner;
    private readonly TextBox _productModel = new();
    private readonly TextBox _notes = new();
    private readonly TextBox _outputPath = new();
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new System.Windows.Media.FontFamily("Consolas") };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _exportButton = new() { Content = "校验并导出配方" };
    private bool _applying;
    private string _autoPath = "";

    public ExportPage(UndistortionWorkspaceControl owner)
    {
        _owner = owner;
        var root = new StackPanel { Margin = new Thickness(14) };
        var metaBox = new GroupBox { Header = "导出元数据" };
        var meta = new StackPanel { Margin = new Thickness(10) };
        meta.Children.Add(new TextBlock { Text = "RecipeId 自动取输出文件名；产品型号与备注进入 .bin 元数据。" });
        meta.Children.Add(new TextBlock { Text = "产品型号", Margin = new Thickness(0, 6, 0, 2) });
        meta.Children.Add(_productModel);
        meta.Children.Add(new TextBlock { Text = "备注", Margin = new Thickness(0, 6, 0, 2) });
        meta.Children.Add(_notes);
        meta.Children.Add(new TextBlock { Text = "输出文件", Margin = new Thickness(0, 6, 0, 2) });
        var pathRow = new Grid();
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pathRow.Children.Add(_outputPath);
        var browse = new Button { Content = "浏览…", Margin = new Thickness(6, 0, 0, 0) };
        Grid.SetColumn(browse, 1);
        pathRow.Children.Add(browse);
        meta.Children.Add(pathRow);
        meta.Children.Add(_exportButton);
        metaBox.Content = meta;
        root.Children.Add(metaBox);

        var summaryBox = new GroupBox { Header = "导出摘要", Margin = new Thickness(0, 12, 0, 0) };
        var summaryPanel = new StackPanel { Margin = new Thickness(10) };
        summaryPanel.Children.Add(_summary);
        summaryPanel.Children.Add(_status);
        summaryBox.Content = summaryPanel;
        root.Children.Add(summaryBox);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };

        browse.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog
            {
                Filter = "UndistortionV2 配方 (*.bin)|*.bin",
                AddExtension = true,
                FileName = string.IsNullOrWhiteSpace(_owner.Session.Draft.Meta.RecipeId)
                    ? "recipe"
                    : _owner.Session.Draft.Meta.RecipeId,
                InitialDirectory = Directory.Exists(_owner.Options.RecipeRoot) ? _owner.Options.RecipeRoot : _owner.Options.DataRoot,
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) == true) _outputPath.Text = dlg.FileName;
        };
        _exportButton.Click += async (_, _) => await ExportAsync();
        _productModel.LostFocus += (_, _) => CommitMeta();
        _notes.LostFocus += (_, _) => CommitMeta();
        _owner.Session.DraftLoaded += (_, _) => { SetDefaultPath(); RefreshSummary(); };
        _owner.Session.Changed += (_, _) => RefreshSummary();
        Loaded += (_, _) => RefreshSummary();
    }

    public void ApplyState(UndistortionUiState state)
    {
        _outputPath.Text = state.LastExportPath ?? "";
    }

    public void CaptureState(UndistortionUiState state)
    {
        state.LastExportPath = _outputPath.Text;
    }

    private void CommitMeta()
    {
        if (_applying) return;
        _owner.Session.CommitMeta(_productModel.Text, _notes.Text);
    }

    private void SetDefaultPath()
    {
        UndistortionRecipe d = _owner.Session.Draft;
        if (!string.IsNullOrWhiteSpace(_outputPath.Text) && _outputPath.Text != _autoPath) return;
        string name = string.IsNullOrWhiteSpace(d.Meta.RecipeId) ? "recipe" : d.Meta.RecipeId;
        _autoPath = Path.Combine(_owner.Options.RecipeRoot, name + ".bin");
        _outputPath.Text = _autoPath;
    }

    private void RefreshSummary()
    {
        UndistortionSession s = _owner.Session;
        _summary.Text = UiFormat.Recipe(s.Draft, s.Readiness, s.DraftSourcePath, s.DraftSourceHash);
        _exportButton.IsEnabled = s.Readiness.ExportReady;
        _applying = true;
        if (!_productModel.IsFocused) _productModel.Text = s.Draft.Meta.ProductModel;
        if (!_notes.IsFocused) _notes.Text = s.Draft.Meta.Notes;
        _applying = false;
    }

    private async Task ExportAsync()
    {
        UndistortionSession s = _owner.Session;
        if (!s.Readiness.ExportReady) { SetStatus("配方未就绪，无法导出。"); return; }
        CommitMeta();
        string path = _outputPath.Text.Trim();
        if (path.Length == 0) { SetStatus("请先选择输出路径。"); return; }
        path = Path.GetFullPath(path);
        if (!path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) path += ".bin";
        if (File.Exists(path))
        {
            var answer = MessageBox.Show(Window.GetWindow(this),
                $"文件已存在，是否覆盖？\n{path}", "导出配方", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
        }
        _exportButton.IsEnabled = false;
        _status.Text = "正在导出…";
        try
        {
            await Task.Yield();
            UndistortionExportResult exported = s.Export(path);
            _outputPath.Text = exported.BinPath;
            _autoPath = exported.BinPath;
            _owner.UiState.LastExportPath = exported.BinPath;
            _owner.Log($"[export] 已导出: {exported.BinPath}（fileSha={exported.FileSha256[..16]}…）");
            _owner.Log("[export] 批量页仍需手动重新加载，未自动替换其冻结配方。");
            _owner.SetStatus("配方已导出；批量页不会自动替换已加载的配方");
            _status.Text = $"已导出: {exported.BinPath}{Environment.NewLine}文件 SHA: {exported.FileSha256}{Environment.NewLine}" +
                           "批量页仍需手动重新加载。";
        }
        catch (Exception ex)
        {
            _status.Text = "导出失败: " + ex.Message;
            _owner.Log("[export] 导出失败: " + ex.Message);
            _owner.SetStatus("导出失败");
        }
        finally
        {
            RefreshSummary();
        }
    }

    private void SetStatus(string message)
    {
        _status.Text = message;
        _owner.SetStatus(message);
    }
}
