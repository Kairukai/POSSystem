using SnackPOS.Core;
using SnackPOS.Core.Reports;

namespace SnackPOS.Tests;

public class ExpenseTests
{
    private static readonly DateOnly Dec = new(2026, 12, 1);
    private static readonly DateOnly Jan = new(2027, 1, 1);

    [Fact]
    public void Expenses_belong_to_their_month()
    {
        using var shop = new TestShop();
        shop.Expenses.AddExpense(new DateOnly(2026, 12, 15), " Rent ", 800000);
        shop.Expenses.AddExpense(Dec, "Electricity", 250050);
        shop.Expenses.AddExpense(Jan, "Rent", 800000);

        var dec = shop.Expenses.GetExpenses(new DateOnly(2026, 12, 31));
        Assert.Equal(["Rent", "Electricity"], dec.Select(e => e.Name));
        Assert.All(dec, e => Assert.Equal(Dec, e.Month));
        Assert.Equal(1050050, shop.Expenses.GetTotal(Dec));
        Assert.Equal(800000, shop.Expenses.GetTotal(Jan));
        Assert.Equal(0, shop.Expenses.GetTotal(new DateOnly(2027, 2, 1)));
    }

    [Fact]
    public void Expenses_can_be_changed_and_deleted()
    {
        using var shop = new TestShop();
        var id = shop.Expenses.AddExpense(Dec, "Water", 30000);
        shop.Expenses.UpdateExpense(id, "Water bill", 45000);
        Assert.Equal(("Water bill", 45000L), shop.Expenses.GetExpenses(Dec).Select(e => (e.Name, e.AmountMinor)).Single());

        shop.Expenses.DeleteExpense(id);
        Assert.Empty(shop.Expenses.GetExpenses(Dec));
        Assert.Throws<UserFacingException>(() => shop.Expenses.UpdateExpense(id, "Water", 1));
    }

    [Fact]
    public void Blank_names_and_non_positive_amounts_are_refused()
    {
        using var shop = new TestShop();
        Assert.Throws<UserFacingException>(() => shop.Expenses.AddExpense(Dec, "  ", 100));
        Assert.Throws<UserFacingException>(() => shop.Expenses.AddExpense(Dec, "Rent", 0));
        Assert.Throws<UserFacingException>(() => shop.Expenses.AddExpense(Dec, "Rent", -5));
        Assert.Throws<UserFacingException>(() => shop.Expenses.AddExpense(Dec, new string('x', ExpenseService.MaxNameLength + 1), 5));
    }

    [Fact]
    public void Copying_takes_the_latest_earlier_month_with_expenses()
    {
        using var shop = new TestShop();
        shop.Expenses.AddExpense(new DateOnly(2026, 10, 1), "Old", 100);
        shop.Expenses.AddExpense(Dec, "Rent", 800000);
        shop.Expenses.AddExpense(Dec, "Internet", 150000);

        var feb = new DateOnly(2027, 2, 1); // January is empty: copies from December
        Assert.Equal(Dec, shop.Expenses.GetPreviousMonthWithExpenses(feb));
        Assert.Equal(2, shop.Expenses.CopyFromPreviousMonth(feb));
        Assert.Equal(["Rent", "Internet"], shop.Expenses.GetExpenses(feb).Select(e => e.Name));
        Assert.Equal(2, shop.Expenses.GetExpenses(Dec).Count); // source untouched

        Assert.Throws<UserFacingException>(() => shop.Expenses.CopyFromPreviousMonth(feb)); // already has some
        Assert.Equal(0, shop.Expenses.CopyFromPreviousMonth(new DateOnly(2026, 9, 1)));    // nothing earlier
        Assert.Null(shop.Expenses.GetPreviousMonthWithExpenses(new DateOnly(2026, 10, 1)));
    }

    [Fact]
    public void Month_helpers()
    {
        Assert.Equal(new DateOnly(2027, 2, 1), ExpenseService.MonthOf(new DateOnly(2027, 2, 28)));
        Assert.Equal(new DateOnly(2028, 2, 29), ExpenseService.EndOfMonth(new DateOnly(2028, 2, 3)));
        Assert.Equal(new DateOnly(2026, 12, 31), ExpenseService.EndOfMonth(Dec));
    }
}
