using SnackPOS.Core;
using SnackPOS.Core.Sales;

namespace SnackPOS.Tests;

public class OrderTests
{
    private static Order Sample()
    {
        var order = new Order(20);
        order.Add(1, "Latte", "Small", 100_00);
        order.Add(2, "Chips", "", 25_00, 2);
        return order;
    }

    [Fact]
    public void Totals()
    {
        var order = Sample();
        Assert.Equal(150_00, order.SubtotalMinor);
        Assert.Equal(0, order.DiscountMinor);
        Assert.Equal(150_00, order.TotalMinor);
        Assert.Equal(3, order.ItemCount);
    }

    [Fact]
    public void Tapping_the_same_size_again_adds_to_the_line()
    {
        var order = Sample();
        order.Add(1, "Latte", "Small", 100_00);
        Assert.Equal(2, order.Lines.Count);
        Assert.Equal(2, order.Lines[0].Quantity);
        Assert.Equal("Latte (Small)", order.Lines[0].DisplayName);
        Assert.Equal("Chips", order.Lines[1].DisplayName);
    }

    [Fact]
    public void Plus_minus_and_remove()
    {
        var order = Sample();
        order.Increment(2);
        Assert.Equal(3, order.Lines[1].Quantity);
        order.Decrement(1);
        Assert.Single(order.Lines);
        order.SetQuantity(2, 0);
        Assert.True(order.IsEmpty);
    }

    [Fact]
    public void Quantity_is_capped()
    {
        var order = new Order();
        order.Add(1, "X", "", 100, 5000);
        Assert.Equal(Order.MaxQuantityPerLine, order.Lines[0].Quantity);
    }

    [Fact]
    public void Senior_discount_is_twenty_percent_rounded_to_the_centavo()
    {
        var order = new Order(20);
        order.Add(1, "Odd", "", 33_33);
        order.Discount = DiscountKind.Senior;
        Assert.Equal(6_67, order.DiscountMinor); // 666.6 centavos → 667
        Assert.Equal(26_66, order.TotalMinor);
    }

    [Fact]
    public void Clear_starts_over_and_removes_discount()
    {
        var order = Sample();
        order.Discount = DiscountKind.Pwd;
        order.Clear();
        Assert.True(order.IsEmpty);
        Assert.Equal(DiscountKind.None, order.Discount);
    }
}

public class SalesServiceTests
{
    [Fact]
    public void Cash_sale_saves_everything_and_takes_ingredients_from_stock()
    {
        using var shop = new TestShop();
        var latte = shop.AddLatte();
        var chips = shop.AddChips();
        shop.Inventory.Restock(shop.Beans, 1000);
        shop.Inventory.Restock(shop.Milk, 2000);
        shop.Inventory.Restock(shop.Cups, 50);
        shop.Inventory.Restock(chips.SoldAsIsStockItemId!.Value, 10);

        var order = shop.NewOrder();
        TestShop.Add(order, latte, sizeIndex: 1, qty: 2); // 2 large: 36 g beans, 600 ml milk, 2 cups
        TestShop.Add(order, latte, sizeIndex: 0);         // 1 small: 18 g beans, 200 ml milk, 1 cup
        TestShop.Add(order, chips, qty: 3);

        var sale = shop.Sales.CompleteSale(order, Payment.Cash(500_00));

        Assert.Equal(2 * 130_00 + 100_00 + 3 * 25_00, sale.TotalMinor);
        Assert.Equal(500_00 - sale.TotalMinor, sale.ChangeMinor);
        Assert.Equal(PaymentMethod.Cash, sale.PaymentMethod);
        Assert.Equal(SaleStatus.Completed, sale.Status);
        Assert.Equal(new DateOnly(2026, 12, 22), sale.BusinessDate);
        Assert.Equal(6, sale.ItemCount);
        Assert.Equal(["Latte (Large)", "Latte (Small)", "Chips"], sale.Lines.Select(l => l.DisplayName));

        Assert.Equal(1000 - 54, shop.Inventory.GetQuantity(shop.Beans));
        Assert.Equal(2000 - 800, shop.Inventory.GetQuantity(shop.Milk));
        Assert.Equal(50 - 3, shop.Inventory.GetQuantity(shop.Cups));
        Assert.Equal(10 - 3, shop.Inventory.GetQuantity(chips.SoldAsIsStockItemId!.Value));
    }

    [Fact]
    public void Gcash_sale_is_exact_amount_with_optional_reference()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips();
        var order = shop.NewOrder();
        TestShop.Add(order, chips);

        var sale = shop.Sales.CompleteSale(order, Payment.GCash(999_99, " 1234 5678 "));
        Assert.Equal(PaymentMethod.GCash, sale.PaymentMethod);
        Assert.Equal(25_00, sale.AmountTenderedMinor);
        Assert.Equal(0, sale.ChangeMinor);
        Assert.Equal("1234 5678", sale.PaymentReference);
    }

    [Fact]
    public void Not_enough_cash_or_empty_order_is_refused_and_nothing_is_saved()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips();
        Assert.Throws<UserFacingException>(() => shop.Sales.CompleteSale(shop.NewOrder(), Payment.Cash(100_00)));

        var order = shop.NewOrder();
        TestShop.Add(order, chips);
        Assert.Throws<UserFacingException>(() => shop.Sales.CompleteSale(order, Payment.Cash(20_00)));
        Assert.Empty(shop.Sales.GetSales(shop.Reports.Today));
        Assert.Equal(0, shop.Inventory.GetQuantity(chips.SoldAsIsStockItemId!.Value));
    }

    [Fact]
    public void Sale_is_never_blocked_by_stock()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips();
        var order = shop.NewOrder();
        TestShop.Add(order, chips, qty: 2);
        shop.Sales.CompleteSale(order, Payment.Cash(50_00));
        Assert.Equal(-2, shop.Inventory.GetQuantity(chips.SoldAsIsStockItemId!.Value));
    }

    [Fact]
    public void Discount_is_saved_on_the_sale()
    {
        using var shop = new TestShop();
        var latte = shop.AddLatte();
        var order = shop.NewOrder();
        TestShop.Add(order, latte);
        order.Discount = DiscountKind.Senior;
        var sale = shop.Sales.CompleteSale(order, Payment.Cash(80_00));
        Assert.Equal(DiscountKind.Senior, sale.Discount);
        Assert.Equal(20, sale.DiscountPercent);
        Assert.Equal(20_00, sale.DiscountMinor);
        Assert.Equal(80_00, sale.TotalMinor);
        Assert.Equal(0, sale.ChangeMinor);
    }

    [Fact]
    public void Item_without_a_recipe_sells_without_touching_stock()
    {
        using var shop = new TestShop();
        var id = shop.Catalog.AddMenuItem(Core.Catalog.MenuItemInput.Simple("Ice", null, 5_00));
        var order = shop.NewOrder();
        TestShop.Add(order, shop.Catalog.GetMenuItem(id));
        shop.Sales.CompleteSale(order, Payment.Cash(5_00));
        Assert.All(shop.Inventory.GetStockLevels(), l => Assert.Equal(0, l.Quantity));
    }

    [Fact]
    public void Sale_history_keeps_old_names_and_prices_after_menu_changes()
    {
        using var shop = new TestShop();
        var latte = shop.AddLatte();
        var order = shop.NewOrder();
        TestShop.Add(order, latte);
        var sale = shop.Sales.CompleteSale(order, Payment.Cash(100_00));

        shop.Catalog.UpdateMenuItem(latte.Id, new Core.Catalog.MenuItemInput("Café Latte", null,
            [new Core.Catalog.SizeInput("Regular", 120_00, Id: latte.Sizes[0].Id)]));
        var again = shop.Sales.GetSale(sale.Id);
        Assert.Equal("Latte (Small)", again.Lines[0].DisplayName);
        Assert.Equal(100_00, again.Lines[0].UnitPriceMinor);
    }

    [Fact]
    public void Void_puts_stock_back_even_if_the_recipe_changed_since()
    {
        using var shop = new TestShop();
        var latte = shop.AddLatte();
        shop.Inventory.Restock(shop.Milk, 1000);
        var order = shop.NewOrder();
        TestShop.Add(order, latte, qty: 2);
        var sale = shop.Sales.CompleteSale(order, Payment.Cash(200_00));
        Assert.Equal(600, shop.Inventory.GetQuantity(shop.Milk));

        // Recipe changes after the sale: the void must return what was actually taken (400 ml), not 2 × new recipe.
        shop.Catalog.UpdateMenuItem(latte.Id, new Core.Catalog.MenuItemInput("Latte", null,
            [new Core.Catalog.SizeInput("Small", 100_00, [new(shop.Milk, 999)], Id: latte.Sizes[0].Id),
             new Core.Catalog.SizeInput("Large", 130_00, Id: latte.Sizes[1].Id)]));

        shop.Sales.VoidSale(sale.Id, "wrong order");
        Assert.Equal(1000, shop.Inventory.GetQuantity(shop.Milk));
        Assert.Equal(0, shop.Inventory.GetQuantity(shop.Cups));

        var voided = shop.Sales.GetSale(sale.Id);
        Assert.Equal(SaleStatus.Voided, voided.Status);
        Assert.Equal("wrong order", voided.VoidReason);
        Assert.NotNull(voided.VoidedAt);

        Assert.Throws<UserFacingException>(() => shop.Sales.VoidSale(sale.Id));
        Assert.Throws<UserFacingException>(() => shop.Sales.VoidSale(12345));
    }

    [Fact]
    public void Sales_of_a_day_newest_first()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips();
        for (var i = 0; i < 3; i++)
        {
            var order = shop.NewOrder();
            TestShop.Add(order, chips, qty: i + 1);
            shop.Sales.CompleteSale(order, Payment.Cash(100_00));
            shop.Clock.Advance(TimeSpan.FromMinutes(5));
        }
        shop.Clock.SetLocal(2026, 12, 23);
        var tomorrow = shop.NewOrder();
        TestShop.Add(tomorrow, chips);
        shop.Sales.CompleteSale(tomorrow, Payment.Cash(25_00));

        var today = shop.Sales.GetSales(new DateOnly(2026, 12, 22));
        Assert.Equal([3, 2, 1], today.Select(s => s.ItemCount));
        Assert.Single(shop.Sales.GetSales(new DateOnly(2026, 12, 23)));
    }

    [Fact]
    public void Business_date_uses_local_time_not_utc()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips();
        shop.Clock.SetLocal(2026, 12, 23, hour: 7); // 23:00 UTC on the 22nd
        var order = shop.NewOrder();
        TestShop.Add(order, chips);
        Assert.Equal(new DateOnly(2026, 12, 23), shop.Sales.CompleteSale(order, Payment.Cash(25_00)).BusinessDate);
    }
}
