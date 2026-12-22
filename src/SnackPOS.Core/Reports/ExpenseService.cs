using System.Globalization;
using Dapper;
using SnackPOS.Core.Data;

namespace SnackPOS.Core.Reports;

/// <summary>A cost of running the shop in a given month (rent, electricity, …).</summary>
public sealed class Expense
{
    public long Id { get; set; }
    /// <summary>First day of the month the expense belongs to.</summary>
    public DateOnly Month { get; set; }
    public string Name { get; set; } = "";
    public long AmountMinor { get; set; }
}

/// <summary>
/// Monthly expenses, entered by hand. Used with the month's sales to show what is left over
/// (sales − expenses) on the end-of-month report.
/// </summary>
public sealed class ExpenseService(Database db, TimeProvider clock)
{
    public const int MaxNameLength = 60;

    /// <summary>The first day of the month that <paramref name="date"/> falls in.</summary>
    public static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);

    /// <summary>The last day of the month that <paramref name="date"/> falls in.</summary>
    public static DateOnly EndOfMonth(DateOnly date) => MonthOf(date).AddMonths(1).AddDays(-1);

    private static string Key(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private sealed class Row
    {
        public long Id { get; set; }
        public string Month { get; set; } = "";
        public string Name { get; set; } = "";
        public long AmountMinor { get; set; }
    }

    private static Expense ToExpense(Row r) => new()
    {
        Id = r.Id,
        Month = DateOnly.ParseExact(r.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture),
        Name = r.Name,
        AmountMinor = r.AmountMinor,
    };

    /// <summary>The month's expenses, in the order they were entered.</summary>
    public IReadOnlyList<Expense> GetExpenses(DateOnly month)
    {
        using var conn = db.Open();
        return conn.Query<Row>("SELECT id, month, name, amount_minor FROM expenses WHERE month = @m ORDER BY id",
            new { m = Key(MonthOf(month)) }).Select(ToExpense).ToList();
    }

    public long GetTotal(DateOnly month)
    {
        using var conn = db.Open();
        return conn.ExecuteScalar<long>("SELECT COALESCE(SUM(amount_minor), 0) FROM expenses WHERE month = @m",
            new { m = Key(MonthOf(month)) });
    }

    public long AddExpense(DateOnly month, string name, long amountMinor)
    {
        var clean = CleanName(name);
        CheckAmount(amountMinor);
        using var conn = db.Open();
        return conn.ExecuteScalar<long>(
            "INSERT INTO expenses (month, name, amount_minor, created_at) VALUES (@m, @name, @amountMinor, @now); " +
            "SELECT last_insert_rowid();",
            new { m = Key(MonthOf(month)), name = clean, amountMinor, now = clock.GetLocalNow().ToString("o") });
    }

    public void UpdateExpense(long id, string name, long amountMinor)
    {
        var clean = CleanName(name);
        CheckAmount(amountMinor);
        using var conn = db.Open();
        var n = conn.Execute("UPDATE expenses SET name = @clean, amount_minor = @amountMinor WHERE id = @id",
            new { id, clean, amountMinor });
        if (n == 0) throw new UserFacingException("That expense no longer exists.");
    }

    public void DeleteExpense(long id)
    {
        using var conn = db.Open();
        conn.Execute("DELETE FROM expenses WHERE id = @id", new { id });
    }

    /// <summary>The most recent month before <paramref name="month"/> that has expenses, or null.</summary>
    public DateOnly? GetPreviousMonthWithExpenses(DateOnly month)
    {
        using var conn = db.Open();
        var key = conn.ExecuteScalar<string?>("SELECT MAX(month) FROM expenses WHERE month < @m", new { m = Key(MonthOf(month)) });
        return key is null ? null : DateOnly.ParseExact(key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Copies the expenses of the most recent earlier month into <paramref name="month"/> (for bills that repeat,
    /// like rent). Only works while the month has no expenses yet. Returns how many were copied.
    /// </summary>
    public int CopyFromPreviousMonth(DateOnly month)
    {
        var target = Key(MonthOf(month));
        return db.InTransaction((conn, tx) =>
        {
            if (conn.ExecuteScalar<long>("SELECT COUNT(*) FROM expenses WHERE month = @target", new { target }, tx) > 0)
                throw new UserFacingException("This month already has expenses.");
            var source = conn.ExecuteScalar<string?>("SELECT MAX(month) FROM expenses WHERE month < @target", new { target }, tx);
            if (source is null) return 0;
            return conn.Execute(
                "INSERT INTO expenses (month, name, amount_minor, created_at) " +
                "SELECT @target, name, amount_minor, @now FROM expenses WHERE month = @source ORDER BY id",
                new { target, source, now = clock.GetLocalNow().ToString("o") }, tx);
        });
    }

    private static string CleanName(string name)
    {
        var clean = (name ?? "").Trim();
        if (clean.Length == 0) throw new UserFacingException("Please type what the expense is for (for example Rent).");
        if (clean.Length > MaxNameLength) throw new UserFacingException($"Please keep the name under {MaxNameLength} letters.");
        return clean;
    }

    private static void CheckAmount(long amountMinor)
    {
        if (amountMinor <= 0) throw new UserFacingException("Please type an amount bigger than zero.");
    }
}
