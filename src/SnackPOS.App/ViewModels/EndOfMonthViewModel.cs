using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;
using SnackPOS.App.Infrastructure.Printing;
using SnackPOS.Core.Reports;

namespace SnackPOS.App.ViewModels;

/// <summary>
/// End-of-month screen: the month's sales, the month's expenses (entered here), and what is left over.
/// Printable as the end-of-month report.
/// </summary>
public sealed partial class EndOfMonthViewModel(ShopContext ctx, ShellViewModel shell, DateOnly? month = null)
    : PageViewModel(ctx, shell)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private DateOnly _month = ExpenseService.MonthOf(month ?? ctx.Reports.Today);

    public override string Title => "End of month";

    public string MonthName => _month.ToString("MMMM yyyy", Inv);
    public bool CanGoNext => _month < ExpenseService.MonthOf(Ctx.Reports.Today);

    /// <summary>Suggestions shown as quick buttons above the "add expense" form.</summary>
    public IReadOnlyList<string> QuickNames { get; } =
        ["Rent", "Electricity", "Water", "Internet", "Gas (LPG)", "Supplies", "Salaries", "Repairs"];

    public ObservableCollection<ExpenseRowViewModel> Expenses { get; } = [];
    public bool HasExpenses => Expenses.Count > 0;
    public string CurrencySymbol => Ctx.Money.Currency.Symbol;

    // Totals
    [ObservableProperty] private string _salesText = "";
    [ObservableProperty] private string _salesDetail = "";
    [ObservableProperty] private string _expensesText = "";
    [ObservableProperty] private string _expensesCardText = "";
    [ObservableProperty] private string _expensesDetail = "";
    [ObservableProperty] private string _leftOverText = "";
    [ObservableProperty] private string _leftOverLabel = "";
    [ObservableProperty] private bool _isLoss;

    // Copy from an earlier month
    [ObservableProperty] private bool _canCopy;
    [ObservableProperty] private string _copyText = "";

    // New expense form
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _newAmount = "";

    public override void OnShown() => Load();

    private void Load()
    {
        Try(() =>
        {
            Expenses.Clear();
            foreach (var e in Ctx.Expenses.GetExpenses(_month)) Expenses.Add(new ExpenseRowViewModel(this, e, Ctx.Money.FormatPlain(e.AmountMinor)));
            var previous = Expenses.Count == 0 ? Ctx.Expenses.GetPreviousMonthWithExpenses(_month) : null;
            CanCopy = previous is not null;
            CopyText = previous is { } p ? $"Copy the expenses from {p.ToString("MMMM yyyy", Inv)}" : "";
            UpdateTotals();
        }, "load the month");
        OnPropertyChanged(nameof(MonthName));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(HasExpenses));
    }

    private void UpdateTotals()
    {
        var sales = Ctx.Reports.GetSummary(_month, ExpenseService.EndOfMonth(_month));
        var expenses = Expenses.Sum(e => e.AmountMinor);
        var left = sales.NetMinor - expenses;
        SalesText = Money(sales.NetMinor);
        SalesDetail = sales.SalesCount == 1 ? "1 sale" : $"{sales.SalesCount:N0} sales";
        ExpensesText = Money(expenses);
        ExpensesCardText = expenses == 0 ? Money(0) : "− " + Money(expenses);
        ExpensesDetail = Expenses.Count == 0 ? "none added yet" : Expenses.Count == 1 ? "1 expense" : $"{Expenses.Count} expenses";
        IsLoss = left < 0;
        LeftOverText = Money(Math.Abs(left));
        LeftOverLabel = left < 0 ? "Short (expenses are more than sales)" : "Left over (sales − expenses)";
    }

    [RelayCommand]
    private void PreviousMonth()
    {
        _month = _month.AddMonths(-1);
        Load();
    }

    [RelayCommand]
    private void NextMonth()
    {
        if (!CanGoNext) return;
        _month = _month.AddMonths(1);
        Load();
    }

    [RelayCommand]
    private void PickName(string name) => NewName = name;

    [RelayCommand]
    private void Add()
    {
        if (NewName.Trim().Length == 0)
        {
            Shell.ShowMessage("Please type what the expense is for (for example Rent).");
            return;
        }
        if (!Ctx.Money.TryParse(NewAmount, out var amount) || amount <= 0)
        {
            Shell.ShowMessage("Please type the amount (for example 8000 or 2500.50).");
            return;
        }
        if (!Try(() => Ctx.Expenses.AddExpense(_month, NewName, amount), "add the expense")) return;
        NewName = "";
        NewAmount = "";
        Load();
    }

    [RelayCommand]
    private void Copy()
    {
        var copied = 0;
        if (!Try(() => copied = Ctx.Expenses.CopyFromPreviousMonth(_month), "copy the expenses")) return;
        Load();
        if (copied > 0) Shell.ShowToast("Copied. Change any amounts that are different this month.");
    }

    [RelayCommand]
    private void Remove(ExpenseRowViewModel row)
    {
        if (!Try(() => Ctx.Expenses.DeleteExpense(row.Id), "remove the expense")) return;
        Load();
        Shell.ShowToast($"“{row.Name}” removed.");
    }

    [RelayCommand]
    private void Print() => Shell.Navigate(new PrintPreviewViewModel(Ctx, Shell, ReportDocuments.MonthlyReport(Ctx, _month), this));

    /// <summary>Saves an edited row (called when its name or amount box loses focus). Reverts it if invalid.</summary>
    internal void SaveRow(ExpenseRowViewModel row)
    {
        if (!Ctx.Money.TryParse(row.AmountText, out var amount) || amount <= 0)
        {
            Shell.ShowMessage("Please type the amount (for example 8000 or 2500.50).");
            row.Revert();
            return;
        }
        if (row.Name.Trim().Length == 0)
        {
            Shell.ShowMessage("Please type what the expense is for (for example Rent).");
            row.Revert();
            return;
        }
        if (amount == row.AmountMinor && row.Name.Trim() == row.SavedName) return;
        if (Try(() => Ctx.Expenses.UpdateExpense(row.Id, row.Name, amount), "save the expense"))
        {
            row.MarkSaved(row.Name.Trim(), amount, Ctx.Money.FormatPlain(amount));
            UpdateTotals();
        }
        else row.Revert();
    }
}

/// <summary>One expense on the end-of-month screen. Name and amount can be edited in place.</summary>
public sealed partial class ExpenseRowViewModel : ObservableObject
{
    private readonly EndOfMonthViewModel _owner;
    private bool _loading;

    public ExpenseRowViewModel(EndOfMonthViewModel owner, Expense expense, string amountText)
    {
        _owner = owner;
        Id = expense.Id;
        SavedName = expense.Name;
        AmountMinor = expense.AmountMinor;
        _savedAmountText = amountText;
        _name = expense.Name;
        _amountText = amountText;
    }

    public long Id { get; }
    public string SavedName { get; private set; }
    public long AmountMinor { get; private set; }
    private string _savedAmountText;

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _amountText;

    partial void OnNameChanged(string value) { if (!_loading) _owner.SaveRow(this); }
    partial void OnAmountTextChanged(string value) { if (!_loading) _owner.SaveRow(this); }

    internal void MarkSaved(string name, long amountMinor, string amountText)
    {
        SavedName = name;
        AmountMinor = amountMinor;
        _savedAmountText = amountText;
        Set(name, amountText);
    }

    internal void Revert() => Set(SavedName, _savedAmountText);

    private void Set(string name, string amountText)
    {
        _loading = true;
        try
        {
            Name = name;
            AmountText = amountText;
        }
        finally { _loading = false; }
    }
}
