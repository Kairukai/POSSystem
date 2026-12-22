using System.Reflection;
using System.Text.RegularExpressions;
using Dapper;

namespace SnackPOS.Core.Data;

/// <summary>
/// Applies the numbered SQL files in Data/Migrations (embedded in the assembly) in order.
/// The applied version is kept in the schema_version table. Each migration runs in its own transaction.
/// Never edit a migration that has shipped — add a new numbered file instead.
/// </summary>
public sealed partial class Migrator(Database db, IReadOnlyList<Migrator.Migration>? migrations = null)
{
    private readonly IReadOnlyList<Migration> _migrations = migrations ?? All;

    public sealed record Migration(int Version, string Name, string Sql);

    [GeneratedRegex(@"\.Migrations\.(\d{3})_([A-Za-z0-9_]+)\.sql$")]
    private static partial Regex ResourceName();

    public static IReadOnlyList<Migration> All { get; } = LoadMigrations();

    public static int LatestVersion => All.Count == 0 ? 0 : All[^1].Version;

    private static List<Migration> LoadMigrations()
    {
        var asm = typeof(Migrator).Assembly;
        var list = new List<Migration>();
        foreach (var name in asm.GetManifestResourceNames())
        {
            var m = ResourceName().Match(name);
            if (!m.Success) continue;
            using var stream = asm.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            list.Add(new Migration(int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups[2].Value, reader.ReadToEnd()));
        }
        list.Sort((a, b) => a.Version.CompareTo(b.Version));
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Version != i + 1)
                throw new InvalidOperationException($"Migrations must be numbered 001, 002, … without gaps (found {list[i].Version:000}).");
        }
        return list;
    }

    public int CurrentVersion()
    {
        using var conn = db.Open();
        var exists = conn.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_version'") > 0;
        return exists ? conn.ExecuteScalar<int>("SELECT COALESCE(MAX(version), 0) FROM schema_version") : 0;
    }

    public int TargetVersion => _migrations.Count == 0 ? 0 : _migrations[^1].Version;

    public int PendingCount() => _migrations.Count(m => m.Version > CurrentVersion());

    /// <summary>Brings the database up to the latest version. Returns how many migrations ran.</summary>
    public int MigrateToLatest()
    {
        var current = CurrentVersion();
        if (current > TargetVersion)
            throw new InvalidOperationException(
                $"The data file is from a newer version of {AppInfo.AppName} (schema {current}, this app knows {TargetVersion}).");

        using (var conn = db.Open())
        {
            // WAL is persistent per file. SQLite's default synchronous=FULL keeps sales safe on power loss.
            conn.Execute("PRAGMA journal_mode = WAL;");
            conn.Execute("CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL, applied_at TEXT NOT NULL);");
        }

        var ran = 0;
        foreach (var m in _migrations.Where(m => m.Version > current))
        {
            db.InTransaction((conn, tx) =>
            {
                conn.Execute(m.Sql, transaction: tx);
                conn.Execute("INSERT INTO schema_version (version, applied_at) VALUES (@v, @at)",
                    new { v = m.Version, at = DateTimeOffset.Now.ToString("o") }, tx);
            });
            ran++;
        }
        return ran;
    }
}
