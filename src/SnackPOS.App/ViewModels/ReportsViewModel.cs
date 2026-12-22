using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;

namespace SnackPOS.App.ViewModels;

public sealed partial class ReportsViewModel : PageViewModel
{
    private bool _loading;

    public ReportsViewModel(ShopContext ctx, ShellViewModel shell) : base(ctx, shell)
    {
        var today = ctx.Today.ToDateTime(TimeOnly.MinValue);
        _from = today;
        _to = today;
        _rangeName = "Today";
    }

    public override string Title => "Reports";

    [ObservableProperty] private DateTime? _from;
    [ObservableProperty] private DateTime? _to;
    [ObservableProperty] private string _rangeName;

    public ObservableCollection<StatCard> Stats { get; } = [];
    public ObservableCollection<BestSellerRow> BestSellers { get; } = [];
    public ObservableCollection<DayRow> Days { get; } = [];

    [ObservableProperty] private bool _hasSales;

    public bool HasNoSales => !HasSales;
    public bool ShowDays => Days.Count > 1;

    partial void OnHasSalesChanged(bool value) => OnPropertyChanged(nameof(HasNoSales));

    partial void OnFromChanged(DateTime? value)
    {
        if (!_loading) { RangeName = "Chosen dates"; Load(); }
    }

    partial void OnToChanged(DateTime? value)
    {
        if (!_loading) { RangeName = "Chosen dates"; Load(); }
    }

    public override void OnShown() => Load();

    private void SetRange(string name, DateOnly from, DateOnly to)
    {
        _loading = true;
        From = from.ToDateTime(TimeOnly.MinValue);
        To = to.ToDateTime(TimeOnly.MinValue);
        RangeName = name;
        _loading = false;
        Load();
    }

    [RelayCommand] private void Today() => SetRange("Today", Ctx.Today, Ctx.Today);
    [RelayCommand] private void Yesterday() => SetRange("Yesterday", Ctx.Today.AddDays(-1), Ctx.Today.AddDays(-1));
    [RelayCommand] private void Last7Days() => SetRange("Last 7 days", Ctx.Today.AddDays(-6), Ctx.Today);

    [RelayCommand]
    private void ThisMonth() => SetRange("This month", new DateOnly(Ctx.Today.Year, Ctx.Today.Month, 1), Ctx.Today);

    [RelayCommand]
    private void LastMonth()
    {
        var first = new DateOnly(Ctx.Today.Year, Ctx.Today.Month, 1).AddMonths(-1);
        SetRange("Last month", first, first.AddMonths(1).AddDays(-1));
    }

    [RelayCommand]
    private void Print()
    {
        if (From is null || To is null) return;
        var from = DateOnly.FromDateTime(From.Value);
        var to = DateOnly.FromDateTime(To.Value);
        if (to < from) (from, to) = (to, from);
        Shell.Navigate(new PrintPreviewViewModel(Ctx, Shell,
            Infrastructure.Printing.ReportDocuments.SalesReport(Ctx, from, to, RangeName), this));
    }

    private void Load()
    {
        if (From is null || To is null) return;
        var from = DateOnly.FromDateTime(From.Value);
        var to = DateOnly.FromDateTime(To.Value);
        Try(() =>
        {
            var s = Ctx.Reports.GetSummary(from, to);
            Stats.Clear();
            Stats.Add(new StatCard("Total sales", Money(s.NetMinor), $"{s.SalesCount} {(s.SalesCount == 1 ? "sale" : "sales")}, {s.ItemsSold} items", true));
            Stats.Add(new StatCard("Cash", Money(s.CashMinor), "", false));
            Stats.Add(new StatCard("GCash", Money(s.GCashMinor), "", false));
            Stats.Add(new StatCard("Discounts given", Money(s.DiscountMinor),
                s.DiscountedSalesCount == 0 ? "" : $"{s.DiscountedSalesCount} senior/PWD {(s.DiscountedSalesCount == 1 ? "sale" : "sales")}", false));
            Stats.Add(new StatCard("Cancelled", s.VoidedCount.ToString(CultureInfo.InvariantCulture),
                s.VoidedCount == 0 ? "" : Money(s.VoidedMinor) + " (not counted)", false));
            HasSales = s.SalesCount > 0;

            BestSellers.Clear();
            var best = Ctx.Reports.GetBestSellers(from, to, 10);
            var maxQty = best.Count == 0 ? 1 : best.Max(b => b.Quantity);
            var rank = 1;
            foreach (var b in best)
                BestSellers.Add(new BestSellerRow(rank++, b.DisplayName, $"{b.Quantity} sold", Money(b.RevenueMinor), 260.0 * b.Quantity / maxQty));

            Days.Clear();
            var days = Ctx.Reports.GetDailyTotals(from, to);
            var maxDay = days.Count == 0 ? 1 : Math.Max(1, days.Max(d => d.NetMinor));
            foreach (var d in days)
                Days.Add(new DayRow(d.Date.ToString("ddd d MMM", CultureInfo.InvariantCulture), Money(d.NetMinor),
                    $"{d.SalesCount} {(d.SalesCount == 1 ? "sale" : "sales")}", 300.0 * d.NetMinor / maxDay));
            OnPropertyChanged(nameof(ShowDays));
        }, "load the report");
    }
}

public sealed record StatCard(string Label, string Value, string Detail, bool IsMain)
{
    public bool HasDetail => Detail.Length > 0;
}

public sealed record BestSellerRow(int Rank, string Name, string QtyText, string RevenueText, double BarWidth);

public sealed record DayRow(string DateText, string TotalText, string CountText, double BarWidth);
