using System.Globalization;
using Microsoft.Data.Sqlite;
using SnackPOS.Core.Logging;

namespace SnackPOS.Core.Data;

public sealed record BackupInfo(string FilePath, DateTime CreatedAt, string Reason, long SizeBytes)
{
    public string FileName => Path.GetFileName(FilePath);
}

/// <summary>
/// Copies of the database. The app is offline, so these are the only other copy of the shop's records.
/// Files are named snackpos-yyyyMMdd-HHmmss-reason.db; the oldest are deleted when there are more than the
/// keep count. Each backup is optionally also copied to an extra folder (e.g. a USB stick).
/// </summary>
public sealed class BackupService(
    Database db,
    string backupDirectory,
    TimeProvider clock,
    Func<int>? keepCount = null,
    Func<string?>? extraFolder = null,
    FileLog? log = null)
{
    private const string Prefix = "snackpos-";
    private const string StampFormat = "yyyyMMdd-HHmmss";

    public string BackupDirectory { get; } = backupDirectory;

    /// <summary>Makes a backup now. Reason is a short word like "daily", "before-update", "manual".</summary>
    public BackupInfo BackupNow(string reason)
    {
        Directory.CreateDirectory(BackupDirectory);
        var now = clock.GetLocalNow().DateTime;
        var safeReason = new string(reason.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').ToArray());
        if (safeReason.Length == 0) safeReason = "backup";

        var path = Path.Combine(BackupDirectory, $"{Prefix}{now.ToString(StampFormat, CultureInfo.InvariantCulture)}-{safeReason}.db");
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(BackupDirectory, $"{Prefix}{now.ToString(StampFormat, CultureInfo.InvariantCulture)}-{safeReason}-{n}.db");

        // SQLite's online backup API: a consistent copy even while the app is using the database.
        using (var source = db.Open())
        using (var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            dest.Open();
            source.BackupDatabase(dest);
        }
        log?.Info($"Backup made: {path}");

        CopyToExtraFolder(path);
        Prune();
        return Describe(path)!;
    }

    /// <summary>Makes today's backup if there isn't one yet. Called at startup and when closing.</summary>
    public BackupInfo? EnsureDailyBackup()
    {
        if (!File.Exists(db.FilePath)) return null;
        var today = clock.GetLocalNow().DateTime.Date;
        if (ListBackups().Any(b => b.CreatedAt.Date == today)) return null;
        return BackupNow("daily");
    }

    /// <summary>
    /// Backup when the app closes, so the day's sales are safe. Earlier "closing" backups from the same day are
    /// replaced, so opening and closing many times a day doesn't push the daily backups out.
    /// </summary>
    public BackupInfo? BackupOnClose()
    {
        if (!File.Exists(db.FilePath)) return null;
        var info = BackupNow("closing");
        foreach (var old in ListBackups().Where(b => b.Reason.StartsWith("closing", StringComparison.Ordinal) &&
                                                     b.CreatedAt.Date == info.CreatedAt.Date && b.FilePath != info.FilePath))
        {
            try
            {
                File.Delete(old.FilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log?.Error($"Couldn't delete old backup {old.FilePath}", ex);
            }
        }
        return info;
    }

    /// <summary>Backups, newest first.</summary>
    public IReadOnlyList<BackupInfo> ListBackups()
    {
        if (!Directory.Exists(BackupDirectory)) return [];
        return Directory.EnumerateFiles(BackupDirectory, Prefix + "*.db")
            .Select(Describe)
            .OfType<BackupInfo>()
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.FileName, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Replaces the current data with a backup. A "before-restore" backup of the current data is made first,
    /// so a restore can itself be undone. A backup made by an older version is brought up to date (migrated)
    /// after restoring; one made by a newer version is refused.
    /// </summary>
    public void Restore(string backupPath)
    {
        if (!File.Exists(backupPath)) throw new UserFacingException("That backup file can't be found.");
        using (var check = new SqliteConnection(new SqliteConnectionStringBuilder
               { DataSource = backupPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        {
            check.Open();
            using var cmd = check.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check;";
            if (cmd.ExecuteScalar() as string != "ok") throw new UserFacingException("That backup file is damaged and can't be used.");
            if (SchemaVersion(check) > Migrator.LatestVersion)
                throw new UserFacingException("That backup was made by a newer version of SnackPOS. Please update SnackPOS first.");
        }

        BackupNow("before-restore");
        using (var source = new SqliteConnection(new SqliteConnectionStringBuilder
               { DataSource = backupPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        using (var dest = db.Open())
        {
            source.Open();
            source.BackupDatabase(dest);
        }
        // Backups from older versions lack newer tables and columns.
        var ran = new Migrator(db).MigrateToLatest();
        log?.Info($"Restored from backup: {backupPath}" + (ran > 0 ? $" (updated with {ran} migration(s))" : ""));
    }

    private static int SchemaVersion(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_version'";
        if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 0) return 0;
        cmd.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_version";
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private void Prune()
    {
        var keep = Math.Max(1, keepCount?.Invoke() ?? 30);
        foreach (var old in ListBackups().Skip(keep))
        {
            try
            {
                File.Delete(old.FilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log?.Error($"Couldn't delete old backup {old.FilePath}", ex);
            }
        }
    }

    private void CopyToExtraFolder(string path)
    {
        var folder = extraFolder?.Invoke();
        if (string.IsNullOrWhiteSpace(folder)) return;
        try
        {
            if (!Directory.Exists(folder))
            {
                log?.Info($"Extra backup folder not available (USB unplugged?): {folder}");
                return;
            }
            File.Copy(path, Path.Combine(folder, Path.GetFileName(path)), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A missing or full USB stick must never stop the shop.
            log?.Error($"Couldn't copy backup to {folder}", ex);
        }
    }

    private static BackupInfo? Describe(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (!name.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var rest = name[Prefix.Length..];
        if (rest.Length < StampFormat.Length ||
            !DateTime.TryParseExact(rest[..StampFormat.Length], StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return null;
        var reason = rest.Length > StampFormat.Length + 1 ? rest[(StampFormat.Length + 1)..] : "";
        return new BackupInfo(path, at, reason, new FileInfo(path).Length);
    }
}
