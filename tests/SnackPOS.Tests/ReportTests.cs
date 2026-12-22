using SnackPOS.Core;
using SnackPOS.Core.Sales;

namespace SnackPOS.Tests;

public class ReportTests
{
    /// <summary>
    /// Day 22: latte small cash ₱100, 2 chips GCash ₱50, latte large senior cash ₱104 (130 − 26), a voided ₱25 chips.
    /// Day 23: 4 chips cash ₱100.
    /// </summary>
    private static TestShop SampleShop()
    {
        var shop = new TestShop();
        var latte = shop.AddLatte();
        var chips = shop.AddChips();

        var o = shop.NewOrder();
        TestShop.Add(o, latte);
        shop.Sales.CompleteSale(o, Payment.Cash(100_00));

        o = shop.NewOrder();
        TestShop.Add(o, chips, qty: 2);
        shop.Sales.CompleteSale(o, Payment.GCash(50_00));

        o = shop.NewOrder();
        TestShop.Add(o, latte, sizeIndex: 1);
        o.Discount = DiscountKind.Senior;
        shop.Sales.CompleteSale(o, Payment.Cash(200_00));

        o = shop.NewOrder();
        TestShop.Add(o, chips);
        var voided = shop.Sales.CompleteSale(o, Payment.Cash(25_00));
        shop.Sales.VoidSale(voided.Id);

        shop.Clock.SetLocal(2026, 12, 23);
        o = shop.NewOrder();
        TestShop.Add(o, chips, qty: 4);
        shop.Sales.CompleteSale(o, Payment.Cash(100_00));
        return shop;
    }

    [Fact]
    public void Day_summary()
    {
        using var shop = SampleShop();
        var s = shop.Reports.GetSummary(new DateOnly(2026, 12, 22));
        Assert.Equal(3, s.SalesCount);
        Assert.Equal(4, s.ItemsSold);
        Assert.Equal(280_00, s.GrossMinor);
        Assert.Equal(26_00, s.DiscountMinor);
        Assert.Equal(1, s.DiscountedSalesCount);
        Assert.Equal(254_00, s.NetMinor);
        Assert.Equal(204_00, s.CashMinor);
        Assert.Equal(50_00, s.GCashMinor);
        Assert.Equal(s.NetMinor, s.CashMinor + s.GCashMinor);
        Assert.Equal(1, s.VoidedCount);
        Assert.Equal(25_00, s.VoidedMinor);
    }

    [Fact]
    public void Empty_day_is_all_zeros()
    {
        using var shop = new TestShop();
        var s = shop.Reports.GetSummary(new DateOnly(2027, 1, 1));
        Assert.Equal(0, s.SalesCount);
        Assert.Equal(0, s.NetMinor);
        Assert.Empty(shop.Reports.GetBestSellers(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 1)));
    }

    [Fact]
    public void Range_summary_and_daily_totals()
    {
        using var shop = SampleShop();
        var from = new DateOnly(2026, 12, 22);
        var to = new DateOnly(2026, 12, 23);
        var s = shop.Reports.GetSummary(to, from); // reversed on purpose: still works
        Assert.Equal(4, s.SalesCount);
        Assert.Equal(354_00, s.NetMinor);

        var days = shop.Reports.GetDailyTotals(from, to);
        Assert.Equal([new DayTotal(from, 3, 254_00), new DayTotal(to, 1, 100_00)], days);
    }

    [Fact]
    public void Best_sellers_by_quantity_excluding_voided()
    {
        using var shop = SampleShop();
        var best = shop.Reports.GetBestSellers(new DateOnly(2026, 12, 22), new DateOnly(2026, 12, 23));
        Assert.Equal("Chips", best[0].DisplayName);
        Assert.Equal(6, best[0].Quantity);
        Assert.Equal(150_00, best[0].RevenueMinor);
        Assert.Equal(3, best.Count);
    }

    [Fact]
    public void Cash_count_compares_counted_with_expected()
    {
        using var shop = SampleShop();
        var day = new DateOnly(2026, 12, 22);
        Assert.Equal(1000_00 + 204_00, shop.Reports.GetExpectedCash(day, 1000_00));

        var count = shop.Reports.RecordCashCount(day, 1000_00, 1200_00, "short ₱4?");
        Assert.Equal(1204_00, count.ExpectedMinor);
        Assert.Equal(-4_00, count.DifferenceMinor);

        shop.Reports.RecordCashCount(day, 1000_00, 1204_00);
        var latest = shop.Reports.GetLatestCashCount(day)!;
        Assert.Equal(0, latest.DifferenceMinor);
        Assert.Null(shop.Reports.GetLatestCashCount(new DateOnly(2026, 1, 1)));
        Assert.Throws<UserFacingException>(() => shop.Reports.RecordCashCount(day, -1, 0));
    }
}
