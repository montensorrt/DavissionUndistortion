using System.Windows;
using Undistortion.GUI;

namespace Undistortion.GUI.App;

public sealed class MainWindow : Window
{
    private readonly UndistortionWorkspaceControl _workspace;

    public MainWindow(UndistortionWorkspaceControl workspace)
    {
        _workspace = workspace;
        Title = "去畸变 UndistortionV2";
        MinWidth = 960;
        MinHeight = 640;
        Width = Math.Clamp(workspace.UiState.WindowWidth, 960, SystemParameters.WorkArea.Width);
        Height = Math.Clamp(workspace.UiState.WindowHeight, 640, SystemParameters.WorkArea.Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = workspace;
        Closing += OnClosing;
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        try
        {
            Rect bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            _workspace.UiState.WindowWidth = (int)Math.Max(MinWidth, bounds.Width);
            _workspace.UiState.WindowHeight = (int)Math.Max(MinHeight, bounds.Height);
            _workspace.SaveState();
        }
        finally
        {
            _workspace.Dispose();
        }
    }
}
