using Dapper;
using Microsoft.Data.Sqlite;

namespace SnackPOS.Core.Data;

/// <summary>Opens connections to the shop's SQLite database file.</summary>
public sealed class Database
{
    static Database()
    {
        // Lets Dapper map snake_case columns (price_minor) to PascalCase properties (PriceMinor).
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    private readonly string _connectionString;

    public Database(string filePath)
    {
        FilePath = filePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            ForeignKeys = true,
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString();
    }

    public string FilePath { get; }

    public SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    /// <summary>Runs <paramref name="work"/> in one transaction: either all of it is saved, or none of it.</summary>
    public T InTransaction<T>(Func<SqliteConnection, SqliteTransaction, T> work)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();
        var result = work(conn, tx);
        tx.Commit();
        return result;
    }

    public void InTransaction(Action<SqliteConnection, SqliteTransaction> work) =>
        InTransaction<object?>((c, t) => { work(c, t); return null; });
}
