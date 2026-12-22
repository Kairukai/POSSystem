using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;

namespace SnackPOS.App.ViewModels;

/// <summary>End of day: does the cash in the drawer match the cash sales?</summary>
public sealed partial class CashCountViewModel : PageViewModel
{
    private const string LastFloatKey = "last_opening_float";
    private long _cashSales;

    public CashCountViewModel(ShopContext ctx, ShellViewModel shell) : base(ctx, shell)
    {
        _openingText = ctx.Settings.Get(LastFloatKey) is { } f && long.TryParse(f, out var minor)
            ? ctx.Money.FormatPlain(minor)
            : "";
    }

    public override string Title => "Cash count";

    [ObservableProperty] private string _openingText;
    [ObservableProperty] private string _countedText = "";
    [ObservableProperty] private string _lastCountText = "";

    public string CurrencySymbol => Ctx.Money.Currency.Symbol;
    public string CashSalesText => Money(_cashSales);
    public string ExpectedText => Ctx.Money.TryParse(OpeningOrZero, out var opening) ? Money(opening + _cashSales) : "–";
    public bool HasLastCount => LastCountText.Length > 0;

    public bool HasResult => TryNumbers(out _, out _);
    public bool IsExact => TryNumbers(out var expected, out var counted) && counted == expected;
    public bool IsShort => TryNumbers(out var expected, out var counted) && counted < expected;
    public bool IsOver => TryNumbers(out var expected, out var counted) && counted > expected;
    public string ResultText
    {
        get
        {
            if (!TryNumbers(out var expected, out var counted)) return "";
            if (counted == expected) return "The drawer is exactly right. 👍";
            return counted < expected
                ? $"{Money(expected - counted)} short"
                : $"{Money(counted - expected)} extra";
        }
    }

    private string OpeningOrZero => OpeningText.Trim().Length == 0 ? "0" : OpeningText;

    private bool TryNumbers(out long expected, out long counted)
    {
        expected = counted = 0;
        if (!Ctx.Money.TryParse(OpeningOrZero, out var opening) || !Ctx.Money.TryParse(CountedText, out counted)) return false;
        expected = opening + _cashSales;
        return true;
    }

    partial void OnOpeningTextChanged(string value) => Refresh();
    partial void OnCountedTextChanged(string value) => Refresh();
    partial void OnLastCountTextChanged(string value) => OnPropertyChanged(nameof(HasLastCount));

    private void Refresh()
    {
        foreach (var n in new[] { nameof(ExpectedText), nameof(HasResult), nameof(IsExact), nameof(IsShort), nameof(IsOver), nameof(ResultText), nameof(CashSalesText) })
            OnPropertyChanged(n);
    }

    public override void OnShown()
    {
        Try(() =>
        {
            _cashSales = Ctx.Reports.GetSummary(Ctx.Today).CashMinor;
            var last = Ctx.Reports.GetLatestCashCount(Ctx.Today);
            LastCountText = last is null ? "" :
                $"Last count today at {last.CreatedAt:h:mm tt}: counted {Money(last.CountedMinor)}, expected {Money(last.ExpectedMinor)}" +
                (last.DifferenceMinor == 0 ? " (exactly right)." :
                    last.DifferenceMinor < 0 ? $" ({Money(-last.DifferenceMinor)} short)." : $" ({Money(last.DifferenceMinor)} extra).");
        }, "load today's cash");
        Refresh();
    }

    /// <summary>Today's end-of-day report (includes the saved cash count, if any).</summary>
    [RelayCommand]
    private void Print() => Shell.Navigate(new PrintPreviewViewModel(Ctx, Shell,
        Infrastructure.Printing.ReportDocuments.SalesReport(Ctx, Ctx.Today, Ctx.Today, "Today"), this));

    [RelayCommand]
    private void Save()
    {
        if (!Ctx.Money.TryParse(OpeningOrZero, out var opening))
        {
            Shell.ShowMessage("Please type the cash you started the day with (or leave it empty for none).");
            return;
        }
        if (!Ctx.Money.TryParse(CountedText, out var counted))
        {
            Shell.ShowMessage("Please type how much cash is in the drawer now.");
            return;
        }
        if (!Try(() =>
            {
                Ctx.Reports.RecordCashCount(Ctx.Today, opening, counted);
                Ctx.Settings.Set(LastFloatKey, opening.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }, "save the cash count"))
            return;
        Shell.ShowToast("Cash count saved.");
        CountedText = "";
        OnShown();
    }
}
