using System.IO;
using System.Windows;
using System.Windows.Threading;
using Undistortion.Contracts;
using Undistortion.GUI;

namespace Undistortion.GUI.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool headless = args.Any(x => string.Equals(x, "--smoke-headless", StringComparison.OrdinalIgnoreCase));
        bool smoke = args.Any(x => string.Equals(x, "--smoke", StringComparison.OrdinalIgnoreCase));
        bool stateSmoke = args.Any(x => string.Equals(x, "--smoke-state", StringComparison.OrdinalIgnoreCase));
        string marker = Path.Combine(AppContext.BaseDirectory, "smoke-result.txt");
        try
        {
            if (stateSmoke) return RunStateSmoke(marker);
            var options = UndistortionWorkspaceOptions.Resolve();
            if (headless)
            {
                using var workspace = new UndistortionWorkspaceControl(new UndistortionSession(), options);
                File.WriteAllText(marker,
                    "ok\n" +
                    $"dataRoot={options.DataRoot}\n" +
                    $"tempRoot={options.TempRoot}\n" +
                    $"settings={options.SettingsPath}\n" +
                    "tabs=4\n");
                return 0;
            }

            var app = new Application();
            var session = new UndistortionSession();
            var control = new UndistortionWorkspaceControl(session, options);
            var window = new MainWindow(control);
            string smokeError = "";

            if (smoke)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                timer.Tick += (_, _) => { timer.Stop(); window.Close(); };
                window.Loaded += async (_, _) =>
                {
                    try
                    {
                        int index = Array.FindIndex(args, x => string.Equals(x, "--smoke-recipe", StringComparison.OrdinalIgnoreCase));
                        if (index >= 0 && index + 1 < args.Length)
                            await control.LoadRecipeIntoDraftAsync(args[index + 1]);
                    }
                    catch (Exception ex)
                    {
                        smokeError = ex.ToString();
                    }
                    finally
                    {
                        timer.Start();
                    }
                };
            }

            app.Run(window);
            if (smoke)
            {
                File.WriteAllText(marker, string.IsNullOrEmpty(smokeError) ? "window-ok\n" : "window-failed\n" + smokeError);
                if (!string.IsNullOrEmpty(smokeError)) return 1;
            }
            return 0;
        }
        catch (Exception ex)
        {
            if (headless || smoke || stateSmoke)
            {
                try { File.WriteAllText(marker, "failed\n" + ex); } catch { }
            }
            else
            {
                try
                {
                    MessageBox.Show("UndistortionV2 启动失败:\n" + ex.Message, "去畸变 UndistortionV2",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
                catch
                {
                    // GUI 尚未创建时无法弹窗，返回非零退出码即可。
                }
            }
            return 1;
        }
    }

    /// <summary>UI 状态保存/加载回归：写入 camelCase 设置，构造工作区回填控件，再保存并比对所有字段。</summary>
    private static int RunStateSmoke(string marker)
    {
        // 不使用系统 TEMP（部分环境无写权限）；放在应用输出目录下的临时子目录，测试完删除。
        string dir = Path.Combine(AppContext.BaseDirectory, "state-smoke-" + Guid.NewGuid().ToString("N"));
        string settings = Path.Combine(dir, "settings.json");
        try
        {
            Directory.CreateDirectory(dir);
            var seed = new UndistortionUiState
            {
                WindowWidth = 1666,
                WindowHeight = 999,
                SelectedTab = 2,
                LogVisible = false,
                LastRecipePath = @"X:\state\recipe\last.bin",
                LastMatrixDirectory = @"X:\state\matrix",
                LastImportWidth = 1234,
                LastImportHeight = 5678,
                LastImagePath = @"X:\state\image\last.bmp",
                LastExportPath = @"X:\state\export\out.bin",
                LastBatchRecipePath = @"X:\state\batch\batch.bin",
                LastBatchImagesRoot = @"X:\state\batch\images",
                LastBatchOutputRoot = @"X:\state\batch\out",
                LastBatchReferenceRoot = @"X:\state\batch\ref",
                LastVerifyProfile = "legacy",
            };
            seed.Save(settings);

            var options = new UndistortionWorkspaceOptions
            {
                DataRoot = dir,
                TempRoot = Path.Combine(dir, "tmp"),
                SettingsPath = settings,
                TempRetentionDays = 7,
            };
            using (var workspace = new UndistortionWorkspaceControl(new UndistortionSession(), options))
            {
                // 控件经 ApplyState 回填后，再捕获一次并写盘；如果回填失败，这一步会把字段覆盖成默认值。
                workspace.SaveState();
            }

            UndistortionUiState loaded = UndistortionUiState.Load(settings);
            var errors = new List<string>();
            void Check<T>(string name, T expected, T actual)
            {
                if (!EqualityComparer<T>.Default.Equals(expected, actual))
                    errors.Add($"{name}: expected={expected} actual={actual}");
            }
            Check("windowWidth", seed.WindowWidth, loaded.WindowWidth);
            Check("windowHeight", seed.WindowHeight, loaded.WindowHeight);
            Check("selectedTab", seed.SelectedTab, loaded.SelectedTab);
            Check("logVisible", seed.LogVisible, loaded.LogVisible);
            Check("lastRecipePath", seed.LastRecipePath, loaded.LastRecipePath);
            Check("lastMatrixDirectory", seed.LastMatrixDirectory, loaded.LastMatrixDirectory);
            Check("lastImportWidth", seed.LastImportWidth, loaded.LastImportWidth);
            Check("lastImportHeight", seed.LastImportHeight, loaded.LastImportHeight);
            Check("lastImagePath", seed.LastImagePath, loaded.LastImagePath);
            Check("lastExportPath", seed.LastExportPath, loaded.LastExportPath);
            Check("lastBatchRecipePath", seed.LastBatchRecipePath, loaded.LastBatchRecipePath);
            Check("lastBatchImagesRoot", seed.LastBatchImagesRoot, loaded.LastBatchImagesRoot);
            Check("lastBatchOutputRoot", seed.LastBatchOutputRoot, loaded.LastBatchOutputRoot);
            Check("lastBatchReferenceRoot", seed.LastBatchReferenceRoot, loaded.LastBatchReferenceRoot);
            Check("lastVerifyProfile", seed.LastVerifyProfile, loaded.LastVerifyProfile);

            if (errors.Count > 0)
            {
                File.WriteAllText(marker, "state-failed\n" + string.Join("\n", errors));
                return 1;
            }
            File.WriteAllText(marker, "state-ok\nall UI state fields restored and re-saved\n");
            return 0;
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(marker, "state-failed\n" + ex); } catch { }
            return 1;
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
