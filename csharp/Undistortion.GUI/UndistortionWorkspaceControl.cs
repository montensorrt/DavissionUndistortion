using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Undistortion.Contracts;
using Undistortion.GUI.Pages;
using Undistortion.Pipe;

namespace Undistortion.GUI;

/// <summary>完整工作区控件：左侧图像、右侧四个页面、工具栏、状态栏与悬浮日志。</summary>
public sealed class UndistortionWorkspaceControl : UserControl, IDisposable
{
    private readonly UndistortionWorkspaceOptions _options;
    private readonly UndistortionRunResources _resources;
    private readonly bool _ownsResources;
    private readonly UndistortionPipe _pipe;
    private readonly ImageViewer _viewer = new();
    private readonly TextBox _logBox = new();
    private readonly Border _logOverlay = new();
    private readonly TextBlock _draftSummary = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _statusText = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ProgressBar _progressBar = new() { Height = 8, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    private readonly TabControl _tabs = new();
    private readonly ToggleButton _logToggle = new() { Content = "日志", Margin = new Thickness(6, 0, 0, 0) };
    private readonly RecipeLoadPage _loadPage;
    private readonly DebugPage _debugPage;
    private readonly ExportPage _exportPage;
    private readonly BatchPage _batchPage;
    private readonly List<string> _logLines = [];
    private bool _disposed;

    /// <param name="session">本控件的工作状态。</param>
    /// <param name="options">数据根/临时目录等选项。</param>
    /// <param name="resources">可选共享运行资源；缺省由本控件新建并拥有。注入同一实例可跨控件共用常驻引擎与紧凑表资产缓存。</param>
    public UndistortionWorkspaceControl(UndistortionSession session, UndistortionWorkspaceOptions options,
                                         UndistortionRunResources? resources = null)
    {
        Session = session ?? throw new ArgumentNullException(nameof(session));
        _options = Normalize(options ?? throw new ArgumentNullException(nameof(options)));
        Directory.CreateDirectory(_options.DataRoot);
        Directory.CreateDirectory(_options.RecipeRoot);
        Directory.CreateDirectory(_options.TempRoot);
        _resources = resources ?? new UndistortionRunResources();
        _ownsResources = resources is null;
        _pipe = new UndistortionPipe(new UndistortionPipeOptions
        {
            TempRoot = _options.TempRoot,
            TempRetentionDays = _options.TempRetentionDays,
        }, _resources);
        UiState = UndistortionUiState.Load(_options.SettingsPath);
        _loadPage = new RecipeLoadPage(this);
        _debugPage = new DebugPage(this);
        _exportPage = new ExportPage(this);
        _batchPage = new BatchPage(this);
        BuildUi();
        _loadPage.ApplyState(UiState);
        _debugPage.ApplyState(UiState);
        _exportPage.ApplyState(UiState);
        _batchPage.ApplyState(UiState);
        _tabs.SelectedIndex = Math.Clamp(UiState.SelectedTab, 0, _tabs.Items.Count - 1);
        SetLogVisible(UiState.LogVisible);
        Session.Changed += OnSessionChanged;
        Session.DraftLoaded += OnSessionChanged;
        Session.LoadedRecipeChanged += OnSessionChanged;
        Unloaded += (_, _) => SaveState();
        Loaded += (_, _) => RefreshHeader();
        RefreshHeader();
        Task.Run(() =>
        {
            int removed = _pipe.CleanupExpiredTemp(msg => Log(msg));
            if (removed > 0) Log($"[tmp] 启动清理旧运行目录 {removed} 个");
        });
    }

    public UndistortionSession Session { get; }
    public UndistortionPipe Pipe => _pipe;
    /// <summary>当前控件使用的共享运行资源（TRT 常驻实例 + 紧凑表资产缓存）。</summary>
    public UndistortionRunResources RunResources => _resources;
    public UndistortionWorkspaceOptions Options => _options;
    public UndistortionUiState UiState { get; }
    internal ImageViewer Viewer => _viewer;

    /// <summary>宿主可用：后台解析 .bin 后在 UI 线程替换草稿。</summary>
    public async Task LoadRecipeIntoDraftAsync(string path)
    {
        string full = Path.GetFullPath(path);
        UndistortionLoadedRecipe loaded = await Task.Run(() => UndistortionRecipeCodec.LoadWithHash(full));
        Session.ReplaceDraft(loaded.Recipe, full, loaded.FileSha256);
        Log($"[recipe] 已载入草稿: {full}");
    }

    /// <summary>宿主可用：从矩阵目录构建紧凑表并在 UI 线程替换草稿。</summary>
    public async Task BuildDraftFromMatrixDirectoryAsync(string directory, int width, int height)
    {
        UndistortionRecipe recipe = await _pipe.BuildRecipeFromMatrixDirectoryAsync(directory, width, height, msg => Log(msg));
        Session.ReplaceDraft(recipe);
        Log("[recipe] 已从矩阵目录构建草稿（未导出）");
    }

    public void SelectPage(int index) => _tabs.SelectedIndex = Math.Clamp(index, 0, _tabs.Items.Count - 1);

    private static UndistortionWorkspaceOptions Normalize(UndistortionWorkspaceOptions o)
    {
        if (string.IsNullOrWhiteSpace(o.DataRoot)) return UndistortionWorkspaceOptions.Resolve();
        string data = Path.GetFullPath(o.DataRoot);
        return new UndistortionWorkspaceOptions
        {
            DataRoot = data,
            TempRoot = string.IsNullOrWhiteSpace(o.TempRoot) ? Path.Combine(data, "tmp") : Path.GetFullPath(o.TempRoot),
            SettingsPath = string.IsNullOrWhiteSpace(o.SettingsPath) ? Path.Combine(data, "settings.json") : Path.GetFullPath(o.SettingsPath),
            TempRetentionDays = o.TempRetentionDays > 0 ? o.TempRetentionDays : 7,
        };
    }

    private void BuildUi()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var toolbar = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(18, 38, 63)),
            Padding = new Thickness(12, 8, 12, 8),
            Child = BuildToolbar(),
        };
        root.Children.Add(toolbar);

        var split = new Grid { Margin = new Thickness(8) };
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star), MinWidth = 320 });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 460 });
        var left = new Grid();
        left.Children.Add(_viewer);
        _logOverlay.Background = new SolidColorBrush(Color.FromArgb(220, 12, 20, 32));
        _logOverlay.BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105));
        _logOverlay.BorderThickness = new Thickness(1);
        _logOverlay.CornerRadius = new CornerRadius(8);
        _logOverlay.Margin = new Thickness(8);
        _logOverlay.MaxHeight = 260;
        _logOverlay.VerticalAlignment = VerticalAlignment.Bottom;
        _logOverlay.Padding = new Thickness(10);
        _logBox.IsReadOnly = true;
        _logBox.AcceptsReturn = true;
        _logBox.TextWrapping = TextWrapping.Wrap;
        _logBox.BorderThickness = new Thickness(0);
        _logBox.Background = Brushes.Transparent;
        _logBox.Foreground = Brushes.White;
        _logBox.FontFamily = new FontFamily("Consolas");
        _logBox.FontSize = 12;
        _logBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _logBox.MaxHeight = 220;
        _logOverlay.Child = _logBox;
        left.Children.Add(_logOverlay);
        Grid.SetColumn(left, 0);
        split.Children.Add(left);
        var splitter = new GridSplitter
        {
            Width = 6,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
        };
        Grid.SetColumn(splitter, 1);
        split.Children.Add(splitter);
        AddTab("加载配方", _loadPage);
        AddTab("去畸变调试", _debugPage);
        AddTab("导出配方", _exportPage);
        AddTab("批量测试", _batchPage);
        Grid.SetColumn(_tabs, 2);
        split.Children.Add(_tabs);
        Grid.SetRow(split, 1);
        root.Children.Add(split);

        var bottom = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 5, 12, 5),
        };
        bottom.Child = BuildBottom();
        Grid.SetRow(bottom, 2);
        root.Children.Add(bottom);
        Content = root;
    }

    private UIElement BuildToolbar()
    {
        var panel = new Grid();
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new TextBlock
        {
            Text = "去畸变工作台",
            Foreground = Brushes.White,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 14, 0),
        };
        panel.Children.Add(title);
        _draftSummary.Foreground = new SolidColorBrush(Color.FromRgb(219, 234, 254));
        _draftSummary.FontSize = 12;
        Grid.SetColumn(_draftSummary, 1);
        panel.Children.Add(_draftSummary);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(ToolButton("打开数据目录", (_, _) => OpenDirectory(_options.DataRoot)));
        buttons.Children.Add(ToolButton("打开 tmp", (_, _) =>
        {
            Directory.CreateDirectory(_options.TempRoot);
            OpenDirectory(_options.TempRoot);
        }));
        buttons.Children.Add(ToolButton("清空 tmp", (_, _) => ClearTemp()));
        _logToggle.Click += (_, _) => SetLogVisible(_logToggle.IsChecked == true);
        _logToggle.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(_logToggle);
        Grid.SetColumn(buttons, 2);
        panel.Children.Add(buttons);
        return panel;
    }

    private UIElement BuildBottom()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        grid.Children.Add(_statusText);
        Grid.SetColumn(_progressBar, 1);
        _progressBar.Margin = new Thickness(10, 0, 0, 0);
        grid.Children.Add(_progressBar);
        return grid;
    }

    private static Button ToolButton(string text, RoutedEventHandler click)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0) };
        b.Click += click;
        return b;
    }

    private void AddTab(string title, UserControl page)
    {
        _tabs.Items.Add(new TabItem { Header = title, Content = page });
    }

    private void OnSessionChanged(object? sender, EventArgs e) => RefreshHeader();

    private void RefreshHeader()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(RefreshHeader)); return; }
        string draftId = string.IsNullOrWhiteSpace(Session.Draft.Meta.RecipeId) ? "未导出" : Session.Draft.Meta.RecipeId;
        string loaded = Session.LoadedRecipe is null ? "未加载" : "已加载只读冻结配方";
        _draftSummary.Text = $"草稿: {draftId} · {Session.Readiness.Summary()}    |    批量: {loaded}";
    }

    private void SetLogVisible(bool visible)
    {
        _logOverlay.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _logToggle.IsChecked = visible;
    }

    private void ClearTemp()
    {
        var answer = MessageBox.Show(Window.GetWindow(this),
            "清空 data/tmp/runs 下可识别的运行目录？用户输出目录和配方不会被删除。",
            "清空 tmp", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        int removed = _pipe.ClearTempRuns(msg => Log(msg));
        Log($"[tmp] 手动清空运行目录 {removed} 个");
        SetStatus($"已清空 tmp 运行目录 {removed} 个");
    }

    private void OpenDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", Path.GetFullPath(path)) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log("[open] 打开目录失败: " + ex.Message);
        }
    }

    internal void Log(string line)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action<string>(Log), line);
            return;
        }
        _logLines.Add($"[{DateTime.Now:HH:mm:ss}] {line}");
        if (_logLines.Count > 500) _logLines.RemoveRange(0, _logLines.Count - 500);
        _logBox.Text = string.Join(Environment.NewLine, _logLines);
        _logBox.ScrollToEnd();
    }

    internal void SetStatus(string text)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action<string>(SetStatus), text); return; }
        _statusText.Text = text;
    }

    internal void SetProgress(double? fraction)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action<double?>(SetProgress), fraction); return; }
        if (fraction is null)
        {
            _progressBar.Visibility = Visibility.Collapsed;
            _progressBar.Value = 0;
            return;
        }
        _progressBar.Visibility = Visibility.Visible;
        _progressBar.Value = Math.Clamp(fraction.Value, 0, 1);
    }

    public void SaveState()
    {
        if (_disposed) return;
        try
        {
            UiState.SelectedTab = _tabs.SelectedIndex;
            UiState.LogVisible = _logToggle.IsChecked == true;
            _loadPage.CaptureState(UiState);
            _debugPage.CaptureState(UiState);
            _exportPage.CaptureState(UiState);
            _batchPage.CaptureState(UiState);
            UiState.Save(_options.SettingsPath);
        }
        catch (Exception ex)
        {
            SetStatus("保存界面状态失败: " + ex.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Session.Changed -= OnSessionChanged;
        Session.DraftLoaded -= OnSessionChanged;
        Session.LoadedRecipeChanged -= OnSessionChanged;
        _debugPage.Dispose();
        _pipe.Dispose();
        if (_ownsResources) _resources.Dispose();
    }
}
