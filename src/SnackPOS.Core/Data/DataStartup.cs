using SnackPOS.Core.Logging;

namespace SnackPOS.Core.Data;

/// <summary>What happens to the data file every time the app starts.</summary>
public static class DataStartup
{
    /// <summary>
    /// 1. If the app was updated and the database needs changes, back it up first.
    /// 2. Apply pending migrations.
    /// 3. Make today's backup if there isn't one yet.
    /// </summary>
    public static void Run(Database db, BackupService backups, FileLog? log = null, Migrator? migrator = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(db.FilePath)!);
        var isNew = !File.Exists(db.FilePath);
        migrator ??= new Migrator(db);

        if (!isNew && migrator.PendingCount() > 0)
        {
            log?.Info($"Database at schema {migrator.CurrentVersion()}, app needs {migrator.TargetVersion}: backing up first.");
            backups.BackupNow("before-update");
        }

        var ran = migrator.MigrateToLatest();
        if (ran > 0) log?.Info($"Applied {ran} migration(s); schema is now {migrator.TargetVersion}.");

        backups.EnsureDailyBackup();
    }
}
