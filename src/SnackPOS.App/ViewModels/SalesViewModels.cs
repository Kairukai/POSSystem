using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;
using SnackPOS.Core;
using SnackPOS.Core.Sales;

namespace SnackPOS.App.ViewModels;

// ============================== Sales of a day ==============================

public sealed partial class SalesHistoryViewModel(ShopContext ctx, ShellViewModel shell) : PageViewModel(ctx, shell)
{
    public override string Title => "Sales";

    public ObservableCollection<SaleRow> Rows { get; } = [];

    [ObservableProperty] private DateOnly _date = ctx.Today;
    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private string _paymentsText = "";
    [ObservableProperty] private bool _isEmpty;

    public string DateText => DayName(Date, Ctx.Today);
    public bool CanGoNext => Date < Ctx.Today;

    internal static string DayName(DateOnly date, DateOnly today) =>
        date == today ? "Today" :
        date == today.AddDays(-1) ? "Yesterday" :
        date.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture);

    partial void OnDateChanged(DateOnly value)
    {
        OnPropertyChanged(nameof(DateText));
        OnPropertyChanged(nameof(CanGoNext));
        NextDayCommand.NotifyCanExecuteChanged();
        Load();
    }

    public override void OnShown() => Load();

    private void Load()
    {
        Try(() =>
        {
            var summary = Ctx.Reports.GetSummary(Date);
            SummaryText = summary.SalesCount == 0
                ? "No sales."
                : $"{Money(summary.NetMinor)} from {summary.SalesCount} {(summary.SalesCount == 1 ? "sale" : "sales")}";
            PaymentsText = summary.SalesCount == 0 ? "" :
                $"Cash {Money(summary.CashMinor)}   ·   GCash {Money(summary.GCashMinor)}" +
                (summary.VoidedCount > 0 ? $"   ·   {summary.VoidedCount} cancelled" : "");

            Rows.Clear();
            foreach (var s in Ctx.Sales.GetSales(Date))
            {
                var full = Ctx.Sales.GetSale(s.Id);
                Rows.Add(new SaleRow(full,
                    full.CreatedAt.ToString("h:mm tt", CultureInfo.InvariantCulture),
                    string.Join(", ", full.Lines.Select(l => l.Quantity > 1 ? $"{l.DisplayName} ×{l.Quantity}" : l.DisplayName)),
                    Money(full.TotalMinor),
                    full.PaymentMethod == PaymentMethod.Cash ? "Cash" : "GCash"));
            }
            IsEmpty = Rows.Count == 0;
        }, "load the sales");
    }

    [RelayCommand]
    private void PreviousDay() => Date = Date.AddDays(-1);

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void NextDay() => Date = Date.AddDays(1);

    [RelayCommand]
    private void GoToday() => Date = Ctx.Today;

    [RelayCommand]
    private async Task Open(SaleRow row)
    {
        if (await Shell.ShowDialog(new SaleDetailsViewModel(Ctx, Shell, row.Sale)) is true) Load();
    }
}

public sealed record SaleRow(Sale Sale, string TimeText, string ItemsText, string TotalText, string MethodText)
{
    public bool IsVoided => Sale.Status == SaleStatus.Voided;
    public bool HasDiscount => Sale.DiscountMinor > 0;
    public string Number => $"#{Sale.Id}";
}

// ============================== One sale ==============================

/// <summary>Details of a sale, with "Cancel this sale". Result: true if the sale was cancelled.</summary>
public sealed partial class SaleDetailsViewModel(ShopContext ctx, ShellViewModel shell, Sale sale) : DialogViewModel
{
    private string M(long minor) => ctx.Money.Format(minor);

    public string Title => $"Sale #{sale.Id}";
    public string WhenText => sale.CreatedAt.ToString("dddd d MMMM yyyy, h:mm tt", CultureInfo.InvariantCulture);
    public IReadOnlyList<LineRow> Lines { get; } = sale.Lines
        .Select(l => new LineRow(l.DisplayName, $"{l.Quantity} × {ctx.Money.Format(l.UnitPriceMinor)}", ctx.Money.Format(l.LineTotalMinor)))
        .ToList();
    public bool HasDiscount => sale.DiscountMinor > 0;
    public string SubtotalText => M(sale.SubtotalMinor);
    public string DiscountLabel => $"{(sale.Discount == DiscountKind.Pwd ? "PWD" : "Senior")} discount ({sale.DiscountPercent}%)";
    public string DiscountText => "−" + M(sale.DiscountMinor);
    public string TotalText => M(sale.TotalMinor);
    public string PaymentText => sale.PaymentMethod == PaymentMethod.Cash
        ? $"Cash: received {M(sale.AmountTenderedMinor)}, change {M(sale.ChangeMinor)}"
        : "GCash" + (sale.PaymentReference is { } r ? $" (ref. {r})" : "");
    public bool IsVoided => sale.Status == SaleStatus.Voided;
    public bool CanVoid => !IsVoided;
    public string VoidedText => "Cancelled" +
        (sale.VoidedAt is { } at ? " on " + at.ToString("d MMM, h:mm tt", CultureInfo.InvariantCulture) : "") +
        (string.IsNullOrEmpty(sale.VoidReason) ? "" : $": {sale.VoidReason}");

    [RelayCommand]
    private async Task Void()
    {
        if (!await shell.Confirm($"Cancel sale #{sale.Id}?",
                $"The {M(sale.TotalMinor)} will be taken out of the totals and the items put back in stock. Only do this if the money was given back or never received.",
                "Cancel this sale", "Keep the sale", danger: true))
            return;
        var reason = await shell.AskText("Why was it cancelled?", "Reason (you can leave this empty)", ok: "Done", allowEmpty: true);
        if (reason is null) return;
        try
        {
            ctx.Sales.VoidSale(sale.Id, reason);
            ctx.Log.Info($"Sale {sale.Id} voided.");
            shell.ShowToast("Sale cancelled. Stock put back.");
            Close(true);
        }
        catch (UserFacingException ex)
        {
            shell.ShowMessage(ex.Message);
        }
        catch (Exception ex)
        {
            ctx.Log.Error("Void failed", ex);
            shell.ShowMessage("Couldn't cancel the sale. Please try again.");
        }
    }

    public sealed record LineRow(string Name, string QtyText, string TotalText);
}
