using SnackPOS.Core.Inventory;

namespace SnackPOS.Core.Catalog;

public sealed class Category
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>Something the shop buys and keeps: coffee beans, milk, cups, a packaged snack.</summary>
public sealed class StockItem
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public StockUnit Unit { get; set; }
    /// <summary>Optional pack the item is bought in, e.g. "box" of 1000 ml.</summary>
    public string? PackName { get; set; }
    public long? PackSize { get; set; }
    /// <summary>Warn when stock is at or below this (base units).</summary>
    public long LowStockLevel { get; set; }
    public bool IsActive { get; set; }
    /// <summary>Set when this stock item belongs to a "sold as-is" menu item.</summary>
    public long? SoldAsIsMenuItemId { get; set; }
}

/// <summary>A tile on the sell screen.</summary>
public sealed class MenuItem
{
    public long Id { get; set; }
    public long? CategoryId { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public long? SoldAsIsStockItemId { get; set; }
    public bool IsActive { get; set; }
    public List<MenuItemSize> Sizes { get; set; } = [];

    /// <summary>When the photo was last set, or null if the item has no photo. Changes whenever the photo changes,
    /// so it can be used as a cache key; load the image with <see cref="CatalogService.GetMenuItemPhoto"/>.</summary>
    public string? PhotoUpdatedAt { get; set; }

    public bool HasPhoto => PhotoUpdatedAt is not null;

    public bool IsSoldAsIs => SoldAsIsStockItemId is not null;
    public bool HasSizes => Sizes.Count > 1;
}

public sealed class MenuItemSize
{
    public long Id { get; set; }
    public long MenuItemId { get; set; }
    /// <summary>"" for a single-size item.</summary>
    public string Name { get; set; } = "";
    public long PriceMinor { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
    public List<RecipeLine> Recipe { get; set; } = [];
}

/// <summary>One serving uses <see cref="Quantity"/> base units of a stock item.</summary>
public sealed record RecipeLine(long StockItemId, long Quantity);

// ---- Inputs for add/edit forms ----

public sealed record StockItemInput(
    string Name,
    StockUnit Unit,
    long LowStockLevel = 0,
    string? PackName = null,
    long? PackSize = null);

public sealed record SizeInput(string Name, long PriceMinor, IReadOnlyList<RecipeLine>? Recipe = null, long? Id = null);

public sealed record MenuItemInput(
    string Name,
    long? CategoryId,
    IReadOnlyList<SizeInput> Sizes,
    bool SoldAsIs = false,
    long SoldAsIsLowStockLevel = 0) // sold-as-is only: low-stock warning (pieces) for its stock item
{
    /// <summary>A single-price item (no sizes).</summary>
    public static MenuItemInput Simple(string name, long? categoryId, long priceMinor, IReadOnlyList<RecipeLine>? recipe = null) =>
        new(name, categoryId, [new SizeInput("", priceMinor, recipe)]);

    /// <summary>A packaged item sold as-is: it is its own stock item, counted in pieces.</summary>
    public static MenuItemInput AsIs(string name, long? categoryId, long priceMinor, long lowStockLevel = 0) =>
        new(name, categoryId, [new SizeInput("", priceMinor)], SoldAsIs: true, SoldAsIsLowStockLevel: lowStockLevel);
}
