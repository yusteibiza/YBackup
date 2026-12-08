namespace YBackup.Services;

public static class AppDataPaths
{
    public static string RootDirectory
    {
        get
        {
            var overrideDirectory = Environment.GetEnvironmentVariable("YBACKUP_DATA_DIR");
            return string.IsNullOrWhiteSpace(overrideDirectory)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YBackup")
                : Path.GetFullPath(overrideDirectory);
        }
    }
}
