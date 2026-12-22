using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;

namespace SnackPOS.App.ViewModels;

/// <summary>The admin menu (after the PIN): big buttons to every other screen.</summary>
public sealed partial class MoreViewModel(ShopContext ctx, ShellViewModel shell) : PageViewModel(ctx, shell)
{
    public override string Title => "More";

    public string TodayText { get; private set; } = "";
    public string TodayTotal { get; private set; } = "";
    public string TodaySalesCount { get; private set; } = "";
    public string TodayAverage { get; private set; } = "";
    public string TodayCash { get; private set; } = "";
    public string TodayGCash { get; private set; } = "";
    public string LowStockText { get; private set; } = "";
    public bool HasLowStock { get; private set; }

    public override void OnShown()
    {
        Try(() =>
        {
            var today = Ctx.Reports.GetSummary(Ctx.Today);
            TodayText = today.SalesCount == 0
                ? "No sales yet today."
                : $"Today: {Money(today.NetMinor)} from {today.SalesCount} {(today.SalesCount == 1 ? "sale" : "sales")}.";
            TodayTotal = Money(today.NetMinor);
            TodaySalesCount = today.SalesCount == 1 ? "1 sale" : $"{today.SalesCount} sales";
            TodayAverage = today.SalesCount == 0 ? "–" : Money(today.NetMinor / today.SalesCount);
            TodayCash = Money(today.CashMinor);
            TodayGCash = Money(today.GCashMinor);
            var low = Ctx.Inventory.GetStockLevels(lowOnly: true);
            HasLowStock = low.Count > 0;
            LowStockText = low.Count == 1 ? "1 item is running low" : $"{low.Count} items are running low";
        }, "load today's numbers");
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void OpenMenu() => Shell.Navigate(new MenuAdminViewModel(Ctx, Shell));
    [RelayCommand] private void OpenStock() => Shell.Navigate(new StockViewModel(Ctx, Shell));
    [RelayCommand] private void OpenLowStock() => Shell.Navigate(new StockViewModel(Ctx, Shell) { OnlyLow = true });
    [RelayCommand] private void OpenSales() => Shell.Navigate(new SalesHistoryViewModel(Ctx, Shell));
    [RelayCommand] private void OpenReports() => Shell.Navigate(new ReportsViewModel(Ctx, Shell));
    [RelayCommand] private void OpenCashCount() => Shell.Navigate(new CashCountViewModel(Ctx, Shell));
    [RelayCommand] private void OpenEndOfMonth() => Shell.Navigate(new EndOfMonthViewModel(Ctx, Shell));
    [RelayCommand] private void OpenSettings() => Shell.Navigate(new SettingsViewModel(Ctx, Shell));
}
