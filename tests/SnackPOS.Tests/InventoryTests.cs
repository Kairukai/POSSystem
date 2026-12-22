using SnackPOS.Core;
using SnackPOS.Core.Inventory;

namespace SnackPOS.Tests;

public class InventoryTests
{
    [Fact]
    public void New_stock_item_starts_at_zero_and_is_low()
    {
        using var shop = new TestShop();
        var milk = shop.Milk;
        var level = Assert.Single(shop.Inventory.GetStockLevels(), l => l.StockItemId == milk);
        Assert.Equal(0, level.Quantity);
        Assert.True(level.IsLow);
    }

    [Fact]
    public void Restock_in_units_and_packs()
    {
        using var shop = new TestShop();
        shop.Inventory.Restock(shop.Beans, 1000, "1 kg bag");
        shop.Inventory.RestockPacks(shop.Milk, 3);
        Assert.Equal(1000, shop.Inventory.GetQuantity(shop.Beans));
        Assert.Equal(3000, shop.Inventory.GetQuantity(shop.Milk));

        Assert.Throws<UserFacingException>(() => shop.Inventory.RestockPacks(shop.Beans, 1)); // no pack size
        Assert.Throws<UserFacingException>(() => shop.Inventory.Restock(shop.Beans, 0));
        Assert.Throws<UserFacingException>(() => shop.Inventory.RestockPacks(shop.Milk, -1));
    }

    [Fact]
    public void Count_records_only_the_difference()
    {
        using var shop = new TestShop();
        shop.Inventory.Restock(shop.Cups, 100);
        var diff = shop.Inventory.RecordCount(shop.Cups, 93, "weekly count");
        Assert.Equal(-7, diff);
        Assert.Equal(93, shop.Inventory.GetQuantity(shop.Cups));

        Assert.Equal(0, shop.Inventory.RecordCount(shop.Cups, 93)); // nothing changed, nothing recorded
        var history = shop.Inventory.GetMovements(shop.Cups);
        Assert.Equal(2, history.Count);
        Assert.Equal(MovementKind.Count, history[0].Kind);
        Assert.Equal("weekly count", history[0].Note);
        Assert.Equal(MovementKind.Restock, history[1].Kind);
    }

    [Fact]
    public void Adjustments_with_reasons()
    {
        using var shop = new TestShop();
        shop.Inventory.Restock(shop.Milk, 1000);
        shop.Inventory.Adjust(shop.Milk, -200, "spilled");
        Assert.Equal(800, shop.Inventory.GetQuantity(shop.Milk));
        Assert.Throws<UserFacingException>(() => shop.Inventory.Adjust(shop.Milk, 0));
    }

    [Fact]
    public void Archived_stock_items_cannot_be_changed()
    {
        using var shop = new TestShop();
        var straws = shop.Catalog.AddStockItem(new StockItemInput("Straws", StockUnit.Pieces));
        shop.Catalog.ArchiveStockItem(straws);
        Assert.Throws<UserFacingException>(() => shop.Inventory.Restock(straws, 10));
        Assert.Throws<UserFacingException>(() => shop.Inventory.RecordCount(straws, 10));
        Assert.DoesNotContain(shop.Inventory.GetStockLevels(), l => l.StockItemId == straws);
    }

    [Fact]
    public void Low_stock_list()
    {
        using var shop = new TestShop();
        shop.Inventory.Restock(shop.Beans, 2000); // low level 500 → fine
        shop.Inventory.Restock(shop.Milk, 900);   // low level 1000 → low
        shop.Inventory.Restock(shop.Cups, 20);    // low level 20 → low (at the level counts as low)
        Assert.Equal(["Cups", "Milk"], shop.Inventory.GetStockLevels(lowOnly: true).Select(l => l.Name));
    }

    [Fact]
    public void Servings_left_and_low_ingredients_per_size()
    {
        using var shop = new TestShop();
        var latte = shop.AddLatte();
        shop.Inventory.Restock(shop.Beans, 1000); // 55 servings
        shop.Inventory.Restock(shop.Milk, 900);   // small: 4, large: 3; and low
        shop.Inventory.Restock(shop.Cups, 100);

        var status = shop.Inventory.GetSizeStockStatus();
        var small = status[latte.Sizes[0].Id];
        var large = status[latte.Sizes[1].Id];
        Assert.Equal(4, small.ServingsLeft);
        Assert.Equal(3, large.ServingsLeft);
        Assert.True(small.AnyIngredientLow);
        Assert.Equal(["Milk"], small.LowIngredients);
    }

    [Fact]
    public void Negative_stock_means_zero_servings()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips();
        shop.Inventory.Adjust(chips.SoldAsIsStockItemId!.Value, -3);
        Assert.Equal(0, shop.Inventory.GetSizeStockStatus()[chips.Sizes[0].Id].ServingsLeft);
    }
}
