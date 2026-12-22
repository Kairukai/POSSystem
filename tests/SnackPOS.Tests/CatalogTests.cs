using SnackPOS.Core;
using SnackPOS.Core.Catalog;
using SnackPOS.Core.Inventory;

namespace SnackPOS.Tests;

public class CatalogTests
{
    [Fact]
    public void Categories_keep_their_order_and_can_be_reordered()
    {
        using var shop = new TestShop();
        var drinks = shop.Catalog.AddCategory("Drinks");
        var snacks = shop.Catalog.AddCategory("Snacks");
        Assert.Equal(["Drinks", "Snacks"], shop.Catalog.GetCategories().Select(c => c.Name));

        shop.Catalog.SetCategoryOrder([snacks, drinks]);
        Assert.Equal(["Snacks", "Drinks"], shop.Catalog.GetCategories().Select(c => c.Name));
    }

    [Fact]
    public void Duplicate_and_blank_names_are_refused()
    {
        using var shop = new TestShop();
        shop.Catalog.AddCategory("Drinks");
        var ex = Assert.Throws<UserFacingException>(() => shop.Catalog.AddCategory(" drinks "));
        Assert.Contains("already", ex.Message);
        Assert.Throws<UserFacingException>(() => shop.Catalog.AddCategory("  "));
        Assert.Throws<UserFacingException>(() => shop.Catalog.AddStockItem(new StockItemInput("", StockUnit.Grams)));
    }

    [Fact]
    public void Category_with_items_cannot_be_archived()
    {
        using var shop = new TestShop();
        var drinks = shop.Catalog.AddCategory("Drinks");
        var latte = shop.AddLatte(drinks);
        var ex = Assert.Throws<UserFacingException>(() => shop.Catalog.ArchiveCategory(drinks));
        Assert.Contains("Latte", ex.Message);

        shop.Catalog.ArchiveMenuItem(latte.Id);
        shop.Catalog.ArchiveCategory(drinks);
        Assert.Empty(shop.Catalog.GetCategories());
        Assert.Single(shop.Catalog.GetCategories(includeArchived: true));
    }

    [Fact]
    public void Stock_item_with_pack_is_saved()
    {
        using var shop = new TestShop();
        var item = shop.Catalog.GetStockItem(shop.Milk);
        Assert.Equal("Milk", item.Name);
        Assert.Equal(StockUnit.Milliliters, item.Unit);
        Assert.Equal("box", item.PackName);
        Assert.Equal(1000, item.PackSize);
        Assert.Equal(1000, item.LowStockLevel);
        Assert.True(item.IsActive);
    }

    [Fact]
    public void Pack_size_without_name_gets_a_default_name_and_name_without_size_is_refused()
    {
        using var shop = new TestShop();
        var id = shop.Catalog.AddStockItem(new StockItemInput("Sugar", StockUnit.Grams, PackSize: 1000));
        Assert.Equal("pack", shop.Catalog.GetStockItem(id).PackName);
        Assert.Throws<UserFacingException>(() =>
            shop.Catalog.AddStockItem(new StockItemInput("Syrup", StockUnit.Milliliters, PackName: "bottle")));
        Assert.Throws<UserFacingException>(() =>
            shop.Catalog.AddStockItem(new StockItemInput("Ice", StockUnit.Grams, PackName: "bag", PackSize: 0)));
    }

    [Fact]
    public void Menu_item_with_sizes_and_recipes_round_trips()
    {
        using var shop = new TestShop();
        var latte = shop.AddLatte();
        Assert.False(latte.IsSoldAsIs);
        Assert.True(latte.HasSizes);
        Assert.Equal(["Small", "Large"], latte.Sizes.Select(s => s.Name));
        Assert.Equal([100_00L, 130_00L], latte.Sizes.Select(s => s.PriceMinor));
        Assert.Equal([new RecipeLine(shop.Beans, 18), new RecipeLine(shop.Milk, 300), new RecipeLine(shop.Cups, 1)],
            latte.Sizes[1].Recipe);
    }

    [Fact]
    public void Single_size_item_has_one_unnamed_size()
    {
        using var shop = new TestShop();
        var id = shop.Catalog.AddMenuItem(MenuItemInput.Simple("Hot Choco", null, 80_00, [new(shop.Milk, 250)]));
        var item = shop.Catalog.GetMenuItem(id);
        Assert.False(item.HasSizes);
        Assert.Equal("", Assert.Single(item.Sizes).Name);
    }

    [Fact]
    public void Size_validation()
    {
        using var shop = new TestShop();
        Assert.Throws<UserFacingException>(() => shop.Catalog.AddMenuItem(new MenuItemInput("X", null, [])));
        Assert.Throws<UserFacingException>(() => shop.Catalog.AddMenuItem(new MenuItemInput("X", null,
            [new SizeInput("Small", 100), new SizeInput("", 200)])));
        Assert.Throws<UserFacingException>(() => shop.Catalog.AddMenuItem(new MenuItemInput("X", null,
            [new SizeInput("Small", 100), new SizeInput("small", 200)])));
        Assert.Throws<UserFacingException>(() => shop.Catalog.AddMenuItem(MenuItemInput.Simple("X", null, -1)));
        Assert.Throws<UserFacingException>(() => shop.Catalog.AddMenuItem(MenuItemInput.Simple("X", null, 100,
            [new(shop.Milk, 0)])));
        Assert.Throws<UserFacingException>(() => shop.Catalog.AddMenuItem(MenuItemInput.Simple("X", null, 100,
            [new(shop.Milk, 10), new(shop.Milk, 20)])));
        Assert.Empty(shop.Catalog.GetMenuItems());
    }

    [Fact]
    public void Sold_as_is_item_creates_its_own_stock_item()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips(lowStock: 5);
        Assert.True(chips.IsSoldAsIs);
        var stock = shop.Catalog.GetStockItem(chips.SoldAsIsStockItemId!.Value);
        Assert.Equal("Chips", stock.Name);
        Assert.Equal(StockUnit.Pieces, stock.Unit);
        Assert.Equal(5, stock.LowStockLevel);
        Assert.Equal(chips.Id, stock.SoldAsIsMenuItemId);
        Assert.Equal([new RecipeLine(stock.Id, 1)], Assert.Single(chips.Sizes).Recipe);
    }

    [Fact]
    public void Renaming_sold_as_is_item_renames_its_stock_item_and_vice_versa()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips();
        var stockId = chips.SoldAsIsStockItemId!.Value;

        shop.Catalog.UpdateMenuItem(chips.Id, MenuItemInput.AsIs("Potato Chips", null, 30_00, 8) with
        {
            Sizes = [new SizeInput("", 30_00, Id: chips.Sizes[0].Id)],
        });
        Assert.Equal("Potato Chips", shop.Catalog.GetStockItem(stockId).Name);
        Assert.Equal(8, shop.Catalog.GetStockItem(stockId).LowStockLevel);
        Assert.Equal(30_00, shop.Catalog.GetMenuItem(chips.Id).Sizes[0].PriceMinor);

        shop.Catalog.UpdateStockItem(stockId, new StockItemInput("Chips", StockUnit.Pieces, 8));
        Assert.Equal("Chips", shop.Catalog.GetMenuItem(chips.Id).Name);
        Assert.Throws<UserFacingException>(() =>
            shop.Catalog.UpdateStockItem(stockId, new StockItemInput("Chips", StockUnit.Grams, 8)));
    }

    [Fact]
    public void Sold_as_is_stock_item_cannot_be_archived_directly_but_goes_with_its_menu_item()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips();
        var stockId = chips.SoldAsIsStockItemId!.Value;
        Assert.Throws<UserFacingException>(() => shop.Catalog.ArchiveStockItem(stockId));

        shop.Catalog.ArchiveMenuItem(chips.Id);
        Assert.False(shop.Catalog.GetStockItem(stockId).IsActive);
        Assert.Empty(shop.Catalog.GetMenuItems());

        shop.Catalog.RestoreMenuItem(chips.Id);
        Assert.True(shop.Catalog.GetStockItem(stockId).IsActive);
    }

    [Fact]
    public void Cannot_switch_between_sold_as_is_and_recipe()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips();
        Assert.Throws<UserFacingException>(() =>
            shop.Catalog.UpdateMenuItem(chips.Id, MenuItemInput.Simple("Chips", null, 25_00)));
    }

    [Fact]
    public void Editing_sizes_updates_adds_and_archives()
    {
        using var shop = new TestShop();
        var latte = shop.AddLatte();
        var small = latte.Sizes[0];

        shop.Catalog.UpdateMenuItem(latte.Id, new MenuItemInput("Latte", null,
        [
            new SizeInput("Regular", 110_00, [new(shop.Beans, 20)], Id: small.Id),
            new SizeInput("Jumbo", 150_00, [new(shop.Beans, 36), new(shop.Milk, 400)]),
        ]));

        var updated = shop.Catalog.GetMenuItem(latte.Id);
        Assert.Equal(["Regular", "Jumbo"], updated.Sizes.Select(s => s.Name));
        Assert.Equal(small.Id, updated.Sizes[0].Id); // same size row, so old sales still point to it
        Assert.Equal([new RecipeLine(shop.Beans, 20)], updated.Sizes[0].Recipe);
        Assert.Equal(2, updated.Sizes[1].Recipe.Count);
    }

    [Fact]
    public void Stock_item_used_in_a_recipe_cannot_be_archived()
    {
        using var shop = new TestShop();
        shop.AddLatte();
        var ex = Assert.Throws<UserFacingException>(() => shop.Catalog.ArchiveStockItem(shop.Milk));
        Assert.Contains("Latte", ex.Message);

        var straw = shop.Catalog.AddStockItem(new StockItemInput("Straws", StockUnit.Pieces));
        shop.Catalog.ArchiveStockItem(straw);
        Assert.DoesNotContain(shop.Catalog.GetStockItems(), s => s.Id == straw);
        Assert.Throws<UserFacingException>(() =>
            shop.Catalog.AddMenuItem(MenuItemInput.Simple("Shake", null, 90_00, [new(straw, 1)])));
    }

    [Fact]
    public void Unit_cannot_change_once_used()
    {
        using var shop = new TestShop();
        var sugar = shop.Catalog.AddStockItem(new StockItemInput("Sugar", StockUnit.Grams));
        shop.Catalog.UpdateStockItem(sugar, new StockItemInput("Sugar", StockUnit.Pieces)); // unused: fine
        shop.Inventory.Restock(sugar, 10);
        Assert.Throws<UserFacingException>(() =>
            shop.Catalog.UpdateStockItem(sugar, new StockItemInput("Sugar", StockUnit.Grams)));
    }

    [Fact]
    public void Menu_is_ordered_by_category_then_item_order()
    {
        using var shop = new TestShop();
        var snacks = shop.Catalog.AddCategory("Snacks");
        var drinks = shop.Catalog.AddCategory("Drinks");
        var chips = shop.AddChips(snacks);
        var latte = shop.AddLatte(drinks);
        var nuts = shop.Catalog.AddMenuItem(MenuItemInput.AsIs("Nuts", snacks, 20_00));
        var loose = shop.Catalog.AddMenuItem(MenuItemInput.Simple("Water", null, 15_00));

        Assert.Equal(["Chips", "Nuts", "Latte", "Water"], shop.Catalog.GetMenuItems().Select(m => m.Name));

        shop.Catalog.SetMenuItemOrder([nuts, chips.Id]);
        shop.Catalog.SetCategoryOrder([drinks, snacks]);
        Assert.Equal(["Latte", "Nuts", "Chips", "Water"], shop.Catalog.GetMenuItems().Select(m => m.Name));
        _ = latte;
        _ = loose;
    }
}
