using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using OpenCvSharp;
using Undistortion.Contracts;
using Undistortion.Pipe;
using Window = System.Windows.Window;

namespace Undistortion.GUI.Pages;

internal sealed class DebugPage : UserControl, IDisposable
{
    private readonly UndistortionWorkspaceControl _owner;
    private readonly TextBox _device = new() { Width = 70 };
    private readonly TextBox _imagePath = new();
    private readonly TextBlock _recipeText = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new System.Windows.Media.FontFamily("Consolas") };
    private readonly TextBlock _resultText = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new System.Windows.Media.FontFamily("Consolas") };
    private readonly TextBlock _temporaryText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _runButton = new() { Content = "去畸变" };
    private readonly Button _saveButton = new() { Content = "另存结果…", IsEnabled = false };
    private UndistortionDebugResult? _result;
    private bool _applying;
    private string? _resultTableSha;
    private int _resultDevice = -1;

    public DebugPage(UndistortionWorkspaceControl owner)
    {
        _owner = owner;
        var root = new StackPanel { Margin = new Thickness(14) };

        var recipeBox = new GroupBox { Header = "当前草稿配方" };
        _recipeText.Text = "无配方";
        recipeBox.Content = new Border { Padding = new Thickness(10), Child = _recipeText };
        root.Children.Add(recipeBox);

        var inputBox = new GroupBox { Header = "单图调试", Margin = new Thickness(0, 12, 0, 0) };
        var input = new StackPanel { Margin = new Thickness(10) };
        var deviceRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        deviceRow.Children.Add(new TextBlock { Text = "DeviceId（写入配方） ", VerticalAlignment = VerticalAlignment.Center });
        deviceRow.Children.Add(_device);
        deviceRow.Children.Add(new TextBlock { Text = "   仅 Debug 使用；修改写回草稿，导出后固化。", Foreground = System.Windows.Media.Brushes.Gray, VerticalAlignment = VerticalAlignment.Center });
        input.Children.Add(deviceRow);
        var imageRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        imageRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        imageRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        imageRow.Children.Add(_imagePath);
        var browse = new Button { Content = "浏览…", Margin = new Thickness(6, 0, 0, 0) };
        Grid.SetColumn(browse, 1);
        imageRow.Children.Add(browse);
        input.Children.Add(imageRow);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(_runButton);
        _saveButton.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(_saveButton);
        input.Children.Add(buttons);
        inputBox.Content = input;
        root.Children.Add(inputBox);

        var resultBox = new GroupBox { Header = "本次结果", Margin = new Thickness(0, 12, 0, 0) };
        var resultPanel = new StackPanel { Margin = new Thickness(10) };
        _resultText.Text = "尚未运行。";
        resultPanel.Children.Add(_resultText);
        resultPanel.Children.Add(_temporaryText);
        resultBox.Content = resultPanel;
        root.Children.Add(resultBox);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };

        browse.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Filter = "无损灰度图像 (*.bmp;*.png;*.tif;*.tiff)|*.bmp;*.png;*.tif;*.tiff" };
            if (dlg.ShowDialog(Window.GetWindow(this)) == true) _imagePath.Text = dlg.FileName;
        };
        _runButton.Click += async (_, _) => await RunAsync();
        _saveButton.Click += (_, _) => SaveResult();
        _device.LostFocus += (_, _) => CommitDevice(showMessage: true);
        _device.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) CommitDevice(showMessage: true); };
        _owner.Session.DraftLoaded += (_, _) => ClearResult();
        _owner.Session.Changed += (_, _) => RefreshDraft();
        Loaded += (_, _) => RefreshDraft();
    }

    public void ApplyState(UndistortionUiState state)
    {
        _imagePath.Text = state.LastImagePath ?? "";
    }

    public void CaptureState(UndistortionUiState state)
    {
        state.LastImagePath = _imagePath.Text;
    }

    private void RefreshDraft()
    {
        UndistortionSession s = _owner.Session;
        _recipeText.Text = UiFormat.Recipe(s.Draft, s.Readiness, s.DraftSourcePath, s.DraftSourceHash);
        bool editable = s.Draft.Calibration.TablePack.Length > 0;
        _runButton.IsEnabled = editable;
        _device.IsEnabled = editable;
        if (!_device.IsFocused)
        {
            _applying = true;
            _device.Text = s.Draft.Run.DeviceId.ToString();
            _applying = false;
        }
        if (_result is not null &&
            (_resultTableSha != s.Draft.Calibration.TableSha256 || _resultDevice != s.Draft.Run.DeviceId))
            ClearResult();
    }

    private void CommitDevice(bool showMessage)
    {
        if (_applying) return;
        if (!int.TryParse(_device.Text.Trim(), out int id) || id < 0)
        {
            if (showMessage) _owner.SetStatus("DeviceId 必须是非负整数");
            _owner.Log("[debug] DeviceId 非法");
            _applying = true;
            _device.Text = _owner.Session.Draft.Run.DeviceId.ToString();
            _applying = false;
            return;
        }
        try { _owner.Session.CommitDeviceId(id); }
        catch (Exception ex) { _owner.Log("[debug] DeviceId 提交失败: " + ex.Message); }
    }

    private async Task RunAsync()
    {
        CommitDevice(showMessage: true);
        UndistortionSession session = _owner.Session;
        if (!session.Readiness.DebugReady)
        {
            _owner.SetStatus("配方未就绪，请先加载或构建配方");
            return;
        }
        if (string.IsNullOrWhiteSpace(_imagePath.Text)) { _owner.SetStatus("请先选择图像"); return; }
        var job = new UndistortionDebugJob(
            Path.GetFullPath(_imagePath.Text.Trim()), null,
            session.DraftSourcePath, session.DraftSourceHash);
        UndistortionPreflightResult pre = _owner.Pipe.PrecheckSingle(session.Draft, job);
        if (!pre.Ok)
        {
            string msg = string.Join("；", pre.Issues);
            _owner.SetStatus("调试预检失败: " + msg);
            _owner.Log("[debug] 预检失败: " + msg);
            return;
        }
        ClearResult();
        _runButton.IsEnabled = false;
        _saveButton.IsEnabled = false;
        _owner.UiState.LastImagePath = job.ImagePath;
        _owner.Log($"[debug] 开始: {Path.GetFileName(job.ImagePath)}");
        try
        {
            var progress = new Progress<UndistortionProgress>(p => _owner.SetStatus($"调试: {p.Stage}"));
            UndistortionDebugResult result = await _owner.Pipe.RunSingleAsync(
                session.Draft, job, progress, msg => _owner.Log(msg));
            _result = result;
            _resultTableSha = session.Draft.Calibration.TableSha256;
            _resultDevice = session.Draft.Run.DeviceId;
            if (!result.Ok)
            {
                _resultText.Text = "处理失败: " + result.Message;
                _temporaryText.Text = string.IsNullOrWhiteSpace(result.TempDirectory)
                    ? ""
                    : "失败现场: " + result.TempDirectory;
                _owner.SetStatus("调试失败: " + result.Message);
                _owner.Log("[debug] 失败: " + result.Message);
                return;
            }

            BitmapSource original = MatBitmap.ToBitmapSource(result.Source!);
            BitmapSource output = MatBitmap.ToBitmapSource(result.Output!);
            _owner.Viewer.SetImages(original, output);
            _resultText.Text =
                $"输入: {result.Width}×{result.Height}, CV_8UC1    输出: 同尺寸{Environment.NewLine}" +
                $"耗时: {UiFormat.Timing(result.Timing)}{Environment.NewLine}" +
                UiFormat.Info(result.Info) + Environment.NewLine +
                $"引擎: {(result.EngineReused ? "复用共享常驻实例（未重建 TRT）" : "本次新建常驻实例")}{Environment.NewLine}" +
                $"表资产: {(result.TableAssetCacheHit ? "共享缓存命中（未重做 SHA/idx 全表校验）" : "本次建立并缓存")}{Environment.NewLine}" +
                $"临时结果已按成功策略清理；结果保留在内存中，可“另存结果…”。";
            _temporaryText.Text = "";
            _saveButton.IsEnabled = true;
            _owner.SetStatus($"调试完成: {Path.GetFileName(job.ImagePath)}，Total {result.Timing?.TotalMs:F2} ms");
            _owner.Log($"[debug] 完成: {Path.GetFileName(job.ImagePath)}；引擎{(result.EngineReused ? "复用" : "新建")}，表资产{(result.TableAssetCacheHit ? "缓存命中" : "本次建立")}");
        }
        catch (Exception ex)
        {
            _resultText.Text = "处理失败: " + ex.Message;
            _owner.SetStatus("调试失败: " + ex.Message);
            _owner.Log("[debug] 失败: " + ex.Message);
        }
        finally
        {
            _runButton.IsEnabled = _owner.Session.Readiness.DebugReady;
        }
    }

    private void SaveResult()
    {
        if (_result is null || !_result.Ok || _result.Output is null) return;
        var dlg = new SaveFileDialog
        {
            Filter = "PNG (*.png)|*.png|BMP (*.bmp)|*.bmp|TIFF (*.tif)|*.tif",
            AddExtension = true,
            FileName = Path.GetFileNameWithoutExtension(_imagePath.Text) + "_undistorted",
        };
        var win = Window.GetWindow(this);
        if (dlg.ShowDialog(win) != true) return;
        string path = dlg.FileName;
        if (!IsLosslessImage(path)) { _owner.SetStatus("另存只支持 bmp/png/tif/tiff"); return; }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            if (!Cv2.ImWrite(path, _result.Output)) throw new InvalidOperationException("写图失败");
            _owner.SetStatus("结果已另存: " + path);
            _owner.Log("[debug] 另存结果: " + path);
        }
        catch (Exception ex)
        {
            _owner.SetStatus("另存失败: " + ex.Message);
            _owner.Log("[debug] 另存失败: " + ex.Message);
        }
    }

    private static bool IsLosslessImage(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".bmp" or ".png" or ".tif" or ".tiff";
    }

    private void ClearResult()
    {
        if (_result is not null)
        {
            _result.Dispose();
            _result = null;
        }
        _resultTableSha = null;
        _resultDevice = -1;
        _saveButton.IsEnabled = false;
        _resultText.Text = "尚未运行。";
        _temporaryText.Text = "";
        _owner.Viewer.Clear();
    }

    public void DisposeResult()
    {
        _result?.Dispose();
        _result = null;
    }

    public void Dispose()
    {
        DisposeResult();
    }
}
