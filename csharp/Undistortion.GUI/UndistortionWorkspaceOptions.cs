namespace Undistortion.GUI;

public sealed class UndistortionWorkspaceOptions
{
    public string DataRoot { get; init; } = "";
    public string RecipeRoot => Path.Combine(DataRoot, "recipes");
    public string TempRoot { get; init; } = "";
    public string SettingsPath { get; init; } = "";
    public int TempRetentionDays { get; init; } = 7;

    public static UndistortionWorkspaceOptions Resolve()
    {
        string dataRoot = ResolveDataRoot();
        return new UndistortionWorkspaceOptions
        {
            DataRoot = dataRoot,
            TempRoot = Path.Combine(dataRoot, "tmp"),
            SettingsPath = Path.Combine(dataRoot, "settings.json"),
            TempRetentionDays = 7,
        };
    }

    internal static string ResolveDataRoot()
    {
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (string.Equals(dir.Name, "undistortionV2", StringComparison.OrdinalIgnoreCase))
            {
                string candidate = Path.Combine(dir.FullName, "data");
                return candidate;
            }
            dir = dir.Parent;
        }
        return Path.Combine(AppContext.BaseDirectory, "data");
    }
}
