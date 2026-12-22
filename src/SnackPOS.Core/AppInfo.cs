using System.Reflection;

namespace SnackPOS.Core;

public static class AppInfo
{
    public const string AppName = "SnackPOS";

    /// <summary>Version from Directory.Build.props (e.g. "0.1.0").</summary>
    public static string Version =>
        typeof(AppInfo).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    /// <summary>
    /// Where the shop's data lives: %LOCALAPPDATA%\SnackPOS-Data (database, backups, logs).
    /// NOT %LOCALAPPDATA%\SnackPOS: that is the install folder Velopack owns, replaces on update and deletes on
    /// uninstall. Never move the data inside it.
    /// </summary>
    public static string DataDirectory =>
        Environment.GetEnvironmentVariable(DataDirectoryOverrideVariable) is { Length: > 0 } dev
            ? dev
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName + "-Data");

    /// <summary>For development and testing only: point the app at a throwaway data folder.</summary>
    public const string DataDirectoryOverrideVariable = "SNACKPOS_DATA_DIR";

    public static string DatabasePath => Path.Combine(DataDirectory, "snackpos.db");

    public static string BackupDirectory => Path.Combine(DataDirectory, "Backups");

    public static string LogDirectory => Path.Combine(DataDirectory, "Logs");
}
