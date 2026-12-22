using System.Globalization;
using Dapper;
using SnackPOS.Core.Data;

namespace SnackPOS.Core.Reports;

/// <summary>Totals for a day or a range of days. Cancelled (voided) sales are counted separately, never in the totals.</summary>
public sealed class SalesSummary
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public int SalesCount { get; set; }
    public int ItemsSold { get; set; }
    /// <summary>Before discounts.</summary>
    public long GrossMinor { get; set; }
    public long DiscountMinor { get; set; }
    public int DiscountedSalesCount { get; set; }
    /// <summary>What was actually paid: Gross − Discount = Cash + GCash.</summary>
    public long NetMinor { get; set; }
    public long CashMinor { get; set; }
    public long GCashMinor { get; set; }
    public int VoidedCount { get; set; }
    public long VoidedMinor { get; set; }
}

public sealed record DayTotal(DateOnly Date, int SalesCount, long NetMinor);

public sealed record BestSeller(string ItemName, string SizeName, int Quantity, long RevenueMinor)
{
    public string DisplayName => SizeName.Length == 0 ? ItemName : $"{ItemName} ({SizeName})";
}

public sealed class CashCount
{
    public long Id { get; set; }
    public DateOnly BusinessDate { get; set; }
    /// <summary>Cash in the drawer when the day started (change fund).</summary>
    public long OpeningFloatMinor { get; set; }
    /// <summary>Opening float + cash sales.</summary>
    public long ExpectedMinor { get; set; }
    public long CountedMinor { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Positive = more cash than expected, negative = short.</summary>
    public long DifferenceMinor => CountedMinor - ExpectedMinor;
}

public sealed class ReportService(Database db, TimeProvider clock)
{
    private const string DateFormat = "yyyy-MM-dd";
    private static string D(DateOnly d) => d.ToString(DateFormat, CultureInfo.InvariantCulture);

    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public SalesSummary GetSummary(DateOnly date) => GetSummary(date, date);

    public SalesSummary GetSummary(DateOnly from, DateOnly to)
    {
        if (to < from) (from, to) = (to, from);
        using var conn = db.Open();
        var s = conn.QuerySingle<SalesSummary>(
            "SELECT " +
            "COALESCE(SUM(CASE WHEN status = 'completed' THEN 1 END), 0) AS sales_count, " +
            "COALESCE(SUM(CASE WHEN status = 'completed' THEN subtotal_minor END), 0) AS gross_minor, " +
            "COALESCE(SUM(CASE WHEN status = 'completed' THEN discount_minor END), 0) AS discount_minor, " +
            "COALESCE(SUM(CASE WHEN status = 'completed' AND discount_minor > 0 THEN 1 END), 0) AS discounted_sales_count, " +
            "COALESCE(SUM(CASE WHEN status = 'completed' THEN total_minor END), 0) AS net_minor, " +
            "COALESCE(SUM(CASE WHEN status = 'completed' AND payment_method = 'cash' THEN total_minor END), 0) AS cash_minor, " +
            "COALESCE(SUM(CASE WHEN status = 'completed' AND payment_method = 'gcash' THEN total_minor END), 0) AS g_cash_minor, " +
            "COALESCE(SUM(CASE WHEN status = 'voided' THEN 1 END), 0) AS voided_count, " +
            "COALESCE(SUM(CASE WHEN status = 'voided' THEN total_minor END), 0) AS voided_minor " +
            "FROM sales WHERE business_date BETWEEN @from AND @to",
            new { from = D(from), to = D(to) });
        s.ItemsSold = conn.ExecuteScalar<int>(
            "SELECT COALESCE(SUM(l.quantity), 0) FROM sale_lines l JOIN sales s ON s.id = l.sale_id " +
            "WHERE s.status = 'completed' AND s.business_date BETWEEN @from AND @to", new { from = D(from), to = D(to) });
        s.From = from;
        s.To = to;
        return s;
    }

    /// <summary>One row per day that had sales, oldest first.</summary>
    public IReadOnlyList<DayTotal> GetDailyTotals(DateOnly from, DateOnly to)
    {
        if (to < from) (from, to) = (to, from);
        using var conn = db.Open();
        return conn.Query<(string Date, int Count, long Net)>(
                "SELECT business_date, COUNT(*), SUM(total_minor) FROM sales " +
                "WHERE status = 'completed' AND business_date BETWEEN @from AND @to GROUP BY business_date ORDER BY business_date",
                new { from = D(from), to = D(to) })
            .Select(r => new DayTotal(DateOnly.ParseExact(r.Date, DateFormat, CultureInfo.InvariantCulture), r.Count, r.Net))
            .ToList();
    }

    /// <summary>
    /// Most sold items by quantity. Grouped by the name and size at the time of sale. Revenue is before
    /// order-level discounts.
    /// </summary>
    public IReadOnlyList<BestSeller> GetBestSellers(DateOnly from, DateOnly to, int top = 10)
    {
        if (to < from) (from, to) = (to, from);
        using var conn = db.Open();
        return conn.Query<(string ItemName, string SizeName, int Quantity, long Revenue)>(
                "SELECT l.item_name, l.size_name, SUM(l.quantity) AS qty, SUM(l.line_total_minor) AS revenue " +
                "FROM sale_lines l JOIN sales s ON s.id = l.sale_id " +
                "WHERE s.status = 'completed' AND s.business_date BETWEEN @from AND @to " +
                "GROUP BY l.item_name, l.size_name ORDER BY qty DESC, revenue DESC, l.item_name LIMIT @top",
                new { from = D(from), to = D(to), top })
            .Select(r => new BestSeller(r.ItemName, r.SizeName, r.Quantity, r.Revenue))
            .ToList();
    }

    /// <summary>Cash that should be in the drawer: opening float + today's (non-cancelled) cash sales.</summary>
    public long GetExpectedCash(DateOnly date, long openingFloatMinor) =>
        openingFloatMinor + GetSummary(date).CashMinor;

    /// <summary>Saves an end-of-day cash count. Can be done more than once a day; the latest one counts.</summary>
    public CashCount RecordCashCount(DateOnly date, long openingFloatMinor, long countedMinor, string? note = null)
    {
        if (openingFloatMinor < 0 || countedMinor < 0) throw new UserFacingException("Amounts can't be below zero.");
        var expected = GetExpectedCash(date, openingFloatMinor);
        var now = clock.GetLocalNow();
        using var conn = db.Open();
        var id = conn.ExecuteScalar<long>(
            "INSERT INTO cash_counts (business_date, opening_float_minor, expected_minor, counted_minor, note, created_at) " +
            "VALUES (@date, @openingFloatMinor, @expected, @countedMinor, @note, @at) RETURNING id",
            new
            {
                date = D(date), openingFloatMinor, expected, countedMinor,
                note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), at = now.ToString("o"),
            });
        return new CashCount
        {
            Id = id, BusinessDate = date, OpeningFloatMinor = openingFloatMinor, ExpectedMinor = expected,
            CountedMinor = countedMinor, Note = note, CreatedAt = now,
        };
    }

    /// <summary>The latest cash count for a day, if any.</summary>
    public CashCount? GetLatestCashCount(DateOnly date)
    {
        using var conn = db.Open();
        return conn.Query<(long Id, long Float, long Expected, long Counted, string? Note, string At)>(
                "SELECT id, opening_float_minor, expected_minor, counted_minor, note, created_at FROM cash_counts " +
                "WHERE business_date = @date ORDER BY id DESC LIMIT 1", new { date = D(date) })
            .Select(row => new CashCount
            {
                Id = row.Id, BusinessDate = date, OpeningFloatMinor = row.Float, ExpectedMinor = row.Expected,
                CountedMinor = row.Counted, Note = row.Note, CreatedAt = DateTimeOffset.Parse(row.At, CultureInfo.InvariantCulture),
            })
            .FirstOrDefault();
    }
}
