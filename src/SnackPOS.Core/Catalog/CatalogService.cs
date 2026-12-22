using Dapper;
using Microsoft.Data.Sqlite;
using SnackPOS.Core.Data;
using SnackPOS.Core.Inventory;

namespace SnackPOS.Core.Catalog;

/// <summary>
/// Categories, stock items and menu items (with sizes and recipes). Things that history points to are
/// archived, never deleted.
/// </summary>
public sealed class CatalogService(Database db, TimeProvider clock)
{
    private string Now() => clock.GetLocalNow().ToString("o");

    // ======================= Categories =======================

    public IReadOnlyList<Category> GetCategories(bool includeArchived = false)
    {
        using var conn = db.Open();
        return conn.Query<Category>(
            "SELECT id, name, sort_order, is_active FROM categories " +
            (includeArchived ? "" : "WHERE is_active = 1 ") +
            "ORDER BY sort_order, id").AsList();
    }

    public long AddCategory(string name)
    {
        name = RequireName(name);
        return db.InTransaction((conn, tx) =>
        {
            EnsureUniqueName(conn, tx, "categories", name, null, "There is already a category called “{0}”.");
            var next = conn.ExecuteScalar<int>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM categories", transaction: tx);
            return conn.ExecuteScalar<long>(
                "INSERT INTO categories (name, sort_order) VALUES (@name, @next) RETURNING id", new { name, next }, tx);
        });
    }

    public void RenameCategory(long id, string name)
    {
        name = RequireName(name);
        db.InTransaction((conn, tx) =>
        {
            EnsureUniqueName(conn, tx, "categories", name, id, "There is already a category called “{0}”.");
            conn.Execute("UPDATE categories SET name = @name WHERE id = @id", new { id, name }, tx);
        });
    }

    /// <summary>Hides a category. Only allowed when no active menu item is in it.</summary>
    public void ArchiveCategory(long id)
    {
        db.InTransaction((conn, tx) =>
        {
            var items = conn.Query<string>(
                "SELECT name FROM menu_items WHERE category_id = @id AND is_active = 1 ORDER BY name", new { id }, tx).AsList();
            if (items.Count > 0)
                throw new UserFacingException(
                    $"This category still has items in it ({string.Join(", ", items)}). Move or remove them first.");
            conn.Execute("UPDATE categories SET is_active = 0 WHERE id = @id", new { id }, tx);
        });
    }

    public void RestoreCategory(long id)
    {
        using var conn = db.Open();
        conn.Execute("UPDATE categories SET is_active = 1 WHERE id = @id", new { id });
    }

    /// <summary>Saves the order categories appear in (first id = leftmost tab).</summary>
    public void SetCategoryOrder(IReadOnlyList<long> idsInOrder) => SetOrder("categories", idsInOrder);

    // ======================= Stock items =======================

    private const string StockItemSelect =
        "SELECT s.id, s.name, s.unit AS unit_code, s.pack_name, s.pack_size, s.low_stock_level, s.is_active, " +
        "(SELECT m.id FROM menu_items m WHERE m.sold_as_is_stock_item_id = s.id) AS sold_as_is_menu_item_id " +
        "FROM stock_items s ";

    private sealed class StockItemRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string UnitCode { get; set; } = "";
        public string? PackName { get; set; }
        public long? PackSize { get; set; }
        public long LowStockLevel { get; set; }
        public bool IsActive { get; set; }
        public long? SoldAsIsMenuItemId { get; set; }

        public StockItem ToModel() => new()
        {
            Id = Id, Name = Name, Unit = StockUnits.FromCode(UnitCode), PackName = PackName, PackSize = PackSize,
            LowStockLevel = LowStockLevel, IsActive = IsActive, SoldAsIsMenuItemId = SoldAsIsMenuItemId,
        };
    }

    public IReadOnlyList<StockItem> GetStockItems(bool includeArchived = false)
    {
        using var conn = db.Open();
        return conn.Query<StockItemRow>(StockItemSelect +
                (includeArchived ? "" : "WHERE s.is_active = 1 ") + "ORDER BY s.name COLLATE NOCASE")
            .Select(r => r.ToModel()).ToList();
    }

    public StockItem GetStockItem(long id)
    {
        using var conn = db.Open();
        return conn.QuerySingleOrDefault<StockItemRow>(StockItemSelect + "WHERE s.id = @id", new { id })?.ToModel()
               ?? throw new UserFacingException("That stock item no longer exists.");
    }

    public long AddStockItem(StockItemInput input) =>
        db.InTransaction((conn, tx) => InsertStockItem(conn, tx, input));

    private long InsertStockItem(SqliteConnection conn, SqliteTransaction tx, StockItemInput input)
    {
        var (name, packName, packSize) = ValidateStockItem(input);
        EnsureUniqueName(conn, tx, "stock_items", name, null, "There is already a stock item called “{0}”.");
        return conn.ExecuteScalar<long>(
            "INSERT INTO stock_items (name, unit, pack_name, pack_size, low_stock_level, created_at) " +
            "VALUES (@name, @unit, @packName, @packSize, @low, @now) RETURNING id",
            new { name, unit = input.Unit.ToCode(), packName, packSize, low = input.LowStockLevel, now = Now() }, tx);
    }

    public void UpdateStockItem(long id, StockItemInput input)
    {
        var (name, packName, packSize) = ValidateStockItem(input);
        db.InTransaction((conn, tx) =>
        {
            var row = conn.QuerySingleOrDefault<StockItemRow>(StockItemSelect + "WHERE s.id = @id", new { id }, tx)
                      ?? throw new UserFacingException("That stock item no longer exists.");
            EnsureUniqueName(conn, tx, "stock_items", name, id, "There is already a stock item called “{0}”.");

            if (StockUnits.FromCode(row.UnitCode) != input.Unit)
            {
                var hasHistory = conn.ExecuteScalar<long>(
                    "SELECT COUNT(*) FROM stock_movements WHERE stock_item_id = @id", new { id }, tx) > 0;
                var inRecipes = conn.ExecuteScalar<long>(
                    "SELECT COUNT(*) FROM recipe_lines WHERE stock_item_id = @id", new { id }, tx) > 0;
                if (hasHistory || inRecipes)
                    throw new UserFacingException(
                        $"“{row.Name}” is already in use, so how it is counted can't be changed. Add a new stock item instead.");
            }
            if (row.SoldAsIsMenuItemId is not null && input.Unit != StockUnit.Pieces)
                throw new UserFacingException("Items sold as-is are always counted in pieces.");

            conn.Execute(
                "UPDATE stock_items SET name = @name, unit = @unit, pack_name = @packName, pack_size = @packSize, " +
                "low_stock_level = @low WHERE id = @id",
                new { id, name, unit = input.Unit.ToCode(), packName, packSize, low = input.LowStockLevel }, tx);

            // Keep a sold-as-is menu item's name in step with its stock item.
            if (row.SoldAsIsMenuItemId is { } menuId)
                conn.Execute("UPDATE menu_items SET name = @name WHERE id = @menuId", new { name, menuId }, tx);
        });
    }

    /// <summary>Hides a stock item. Not allowed while an active menu item's recipe uses it.</summary>
    public void ArchiveStockItem(long id)
    {
        db.InTransaction((conn, tx) =>
        {
            var row = conn.QuerySingleOrDefault<StockItemRow>(StockItemSelect + "WHERE s.id = @id", new { id }, tx)
                      ?? throw new UserFacingException("That stock item no longer exists.");
            if (row.SoldAsIsMenuItemId is not null)
                throw new UserFacingException($"“{row.Name}” is a menu item. Remove it from the menu instead.");
            var usedBy = conn.Query<string>(
                "SELECT DISTINCT m.name FROM recipe_lines r " +
                "JOIN menu_item_sizes z ON z.id = r.size_id AND z.is_active = 1 " +
                "JOIN menu_items m ON m.id = z.menu_item_id AND m.is_active = 1 " +
                "WHERE r.stock_item_id = @id ORDER BY m.name", new { id }, tx).AsList();
            if (usedBy.Count > 0)
                throw new UserFacingException(
                    $"“{row.Name}” is used to make: {string.Join(", ", usedBy)}. Take it out of those recipes first.");
            conn.Execute("UPDATE stock_items SET is_active = 0 WHERE id = @id", new { id }, tx);
        });
    }

    public void RestoreStockItem(long id)
    {
        db.InTransaction((conn, tx) =>
        {
            var name = conn.ExecuteScalar<string>("SELECT name FROM stock_items WHERE id = @id", new { id }, tx)
                       ?? throw new UserFacingException("That stock item no longer exists.");
            EnsureUniqueName(conn, tx, "stock_items", name, id, "There is already a stock item called “{0}”.");
            conn.Execute("UPDATE stock_items SET is_active = 1 WHERE id = @id", new { id }, tx);
        });
    }

    private static (string Name, string? PackName, long? PackSize) ValidateStockItem(StockItemInput input)
    {
        var name = RequireName(input.Name);
        if (input.LowStockLevel < 0) throw new UserFacingException("The low-stock warning can't be below zero.");
        var packName = string.IsNullOrWhiteSpace(input.PackName) ? null : input.PackName.Trim();
        var packSize = input.PackSize;
        if (packSize is <= 0) throw new UserFacingException("The pack size must be more than zero.");
        if (packName is not null && packSize is null)
            throw new UserFacingException($"How much is in one {packName}?");
        if (packSize is not null && packName is null) packName = "pack";
        return (name, packName, packSize);
    }

    // ======================= Menu items =======================

    private sealed class SizeRow
    {
        public long Id { get; set; }
        public long MenuItemId { get; set; }
        public string Name { get; set; } = "";
        public long PriceMinor { get; set; }
        public int SortOrder { get; set; }
        public bool IsActive { get; set; }
    }

    private sealed class RecipeRow
    {
        public long SizeId { get; set; }
        public long StockItemId { get; set; }
        public long Quantity { get; set; }
    }

    /// <summary>Menu items with their (active) sizes and recipes, in display order.</summary>
    public IReadOnlyList<MenuItem> GetMenuItems(bool includeArchived = false)
    {
        using var conn = db.Open();
        return LoadMenuItems(conn, null, includeArchived ? null : "m.is_active = 1", null);
    }

    public MenuItem GetMenuItem(long id)
    {
        using var conn = db.Open();
        return LoadMenuItems(conn, null, "m.id = @id", new { id }).SingleOrDefault()
               ?? throw new UserFacingException("That menu item no longer exists.");
    }

    private static List<MenuItem> LoadMenuItems(SqliteConnection conn, SqliteTransaction? tx, string? where, object? args)
    {
        var items = conn.Query<MenuItem>(
            "SELECT m.id, m.category_id, m.name, m.sort_order, m.sold_as_is_stock_item_id, m.is_active, " +
            "p.updated_at AS photo_updated_at " +
            "FROM menu_items m LEFT JOIN categories c ON c.id = m.category_id " +
            "LEFT JOIN menu_item_photos p ON p.menu_item_id = m.id " +
            (where is null ? "" : "WHERE " + where + " ") +
            "ORDER BY COALESCE(c.sort_order, 1000000), m.sort_order, m.name COLLATE NOCASE", args, tx).AsList();
        if (items.Count == 0) return items;

        var byId = items.ToDictionary(i => i.Id);
        var sizes = conn.Query<SizeRow>(
            "SELECT id, menu_item_id, name, price_minor, sort_order, is_active FROM menu_item_sizes " +
            "WHERE is_active = 1 ORDER BY sort_order, id", transaction: tx);
        var sizeById = new Dictionary<long, MenuItemSize>();
        foreach (var s in sizes)
        {
            if (!byId.TryGetValue(s.MenuItemId, out var item)) continue;
            var size = new MenuItemSize
            {
                Id = s.Id, MenuItemId = s.MenuItemId, Name = s.Name, PriceMinor = s.PriceMinor,
                SortOrder = s.SortOrder, IsActive = s.IsActive,
            };
            item.Sizes.Add(size);
            sizeById[s.Id] = size;
        }
        foreach (var r in conn.Query<RecipeRow>("SELECT size_id, stock_item_id, quantity FROM recipe_lines ORDER BY rowid", transaction: tx))
        {
            if (sizeById.TryGetValue(r.SizeId, out var size)) size.Recipe.Add(new RecipeLine(r.StockItemId, r.Quantity));
        }
        return items;
    }

    public long AddMenuItem(MenuItemInput input)
    {
        var name = RequireName(input.Name);
        var sizes = ValidateSizes(input);
        return db.InTransaction((conn, tx) =>
        {
            EnsureUniqueName(conn, tx, "menu_items", name, null, "There is already a menu item called “{0}”.");
            EnsureCategory(conn, tx, input.CategoryId);

            long? asIsStockId = null;
            if (input.SoldAsIs)
                asIsStockId = InsertStockItem(conn, tx, new StockItemInput(name, StockUnit.Pieces, input.SoldAsIsLowStockLevel));

            var nextOrder = conn.ExecuteScalar<int>(
                "SELECT COALESCE(MAX(sort_order), -1) + 1 FROM menu_items WHERE category_id IS @cat",
                new { cat = input.CategoryId }, tx);
            var id = conn.ExecuteScalar<long>(
                "INSERT INTO menu_items (category_id, name, sort_order, sold_as_is_stock_item_id, created_at) " +
                "VALUES (@cat, @name, @nextOrder, @asIsStockId, @now) RETURNING id",
                new { cat = input.CategoryId, name, nextOrder, asIsStockId, now = Now() }, tx);

            SaveSizes(conn, tx, id, sizes, asIsStockId);
            return id;
        });
    }

    /// <summary>
    /// Saves an edited menu item. Sizes with an Id are updated, sizes without one are added, and sizes that are
    /// no longer in the list are archived (old sales still point to them).
    /// </summary>
    public void UpdateMenuItem(long id, MenuItemInput input)
    {
        var name = RequireName(input.Name);
        var sizes = ValidateSizes(input);
        db.InTransaction((conn, tx) =>
        {
            var existing = LoadMenuItems(conn, tx, "m.id = @id", new { id }).SingleOrDefault()
                           ?? throw new UserFacingException("That menu item no longer exists.");
            if (existing.IsSoldAsIs != input.SoldAsIs)
                throw new UserFacingException(
                    "An item can't be switched between “sold as-is” and “made from ingredients”. Add a new item instead.");
            EnsureUniqueName(conn, tx, "menu_items", name, id, "There is already a menu item called “{0}”.");
            EnsureCategory(conn, tx, input.CategoryId);

            if (existing.CategoryId != input.CategoryId)
            {
                var nextOrder = conn.ExecuteScalar<int>(
                    "SELECT COALESCE(MAX(sort_order), -1) + 1 FROM menu_items WHERE category_id IS @cat",
                    new { cat = input.CategoryId }, tx);
                conn.Execute("UPDATE menu_items SET sort_order = @nextOrder WHERE id = @id", new { id, nextOrder }, tx);
            }
            conn.Execute("UPDATE menu_items SET name = @name, category_id = @cat WHERE id = @id",
                new { id, name, cat = input.CategoryId }, tx);

            if (existing.SoldAsIsStockItemId is { } stockId)
            {
                EnsureUniqueName(conn, tx, "stock_items", name, stockId, "There is already a stock item called “{0}”.");
                conn.Execute("UPDATE stock_items SET name = @name, low_stock_level = @low WHERE id = @stockId",
                    new { name, low = input.SoldAsIsLowStockLevel, stockId }, tx);
            }

            var keptIds = sizes.Where(s => s.Id is not null).Select(s => s.Id!.Value).ToHashSet();
            foreach (var unknown in keptIds.Where(k => existing.Sizes.All(s => s.Id != k)))
                throw new InvalidOperationException($"Size {unknown} does not belong to menu item {id}.");
            foreach (var removed in existing.Sizes.Where(s => !keptIds.Contains(s.Id)))
                conn.Execute("UPDATE menu_item_sizes SET is_active = 0 WHERE id = @sid", new { sid = removed.Id }, tx);

            SaveSizes(conn, tx, id, sizes, existing.SoldAsIsStockItemId);
        });
    }

    private void SaveSizes(SqliteConnection conn, SqliteTransaction tx, long menuItemId, IReadOnlyList<SizeInput> sizes, long? asIsStockId)
    {
        for (var i = 0; i < sizes.Count; i++)
        {
            var s = sizes[i];
            long sizeId;
            if (s.Id is { } existingId)
            {
                sizeId = existingId;
                conn.Execute("UPDATE menu_item_sizes SET name = @name, price_minor = @price, sort_order = @i WHERE id = @sizeId",
                    new { name = s.Name, price = s.PriceMinor, i, sizeId }, tx);
                conn.Execute("DELETE FROM recipe_lines WHERE size_id = @sizeId", new { sizeId }, tx);
            }
            else
            {
                sizeId = conn.ExecuteScalar<long>(
                    "INSERT INTO menu_item_sizes (menu_item_id, name, price_minor, sort_order) " +
                    "VALUES (@menuItemId, @name, @price, @i) RETURNING id",
                    new { menuItemId, name = s.Name, price = s.PriceMinor, i }, tx);
            }

            IReadOnlyList<RecipeLine> recipe = asIsStockId is { } stockId ? [new RecipeLine(stockId, 1)] : s.Recipe ?? [];
            foreach (var line in recipe)
            {
                var active = conn.ExecuteScalar<long?>(
                    "SELECT is_active FROM stock_items WHERE id = @id", new { id = line.StockItemId }, tx);
                if (active != 1) throw new UserFacingException("One of the ingredients no longer exists. Please pick it again.");
                conn.Execute("INSERT INTO recipe_lines (size_id, stock_item_id, quantity) VALUES (@sizeId, @stock, @qty)",
                    new { sizeId, stock = line.StockItemId, qty = line.Quantity }, tx);
            }
        }
    }

    private static List<SizeInput> ValidateSizes(MenuItemInput input)
    {
        var sizes = input.Sizes
            .Select(s => s with { Name = (s.Name ?? "").Trim() })
            .ToList();
        if (sizes.Count == 0) throw new UserFacingException("Please type a price.");
        if (input.SoldAsIs && sizes.Count > 1) throw new UserFacingException("Items sold as-is can only have one price.");
        if (sizes.Count > 1)
        {
            if (sizes.Any(s => s.Name.Length == 0))
                throw new UserFacingException("Each size needs a name, for example Small, Medium, Large.");
            var dup = sizes.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dup is not null) throw new UserFacingException($"There are two sizes called “{dup.Key}”.");
        }
        else if (sizes.Count == 1)
        {
            sizes[0] = sizes[0] with { Name = "" };
        }
        foreach (var s in sizes)
        {
            if (s.PriceMinor < 0) throw new UserFacingException("A price can't be below zero.");
            if (s.Recipe is null) continue;
            if (s.Recipe.Any(r => r.Quantity <= 0))
                throw new UserFacingException("Each ingredient amount must be more than zero.");
            if (s.Recipe.GroupBy(r => r.StockItemId).Any(g => g.Count() > 1))
                throw new UserFacingException("The same ingredient is listed twice. Please combine them into one line.");
        }
        return sizes;
    }

    /// <summary>Takes an item off the menu (its sales history stays). A sold-as-is item's stock item goes with it.</summary>
    public void ArchiveMenuItem(long id)
    {
        db.InTransaction((conn, tx) =>
        {
            var stockId = conn.ExecuteScalar<long?>("SELECT sold_as_is_stock_item_id FROM menu_items WHERE id = @id", new { id }, tx);
            conn.Execute("UPDATE menu_items SET is_active = 0 WHERE id = @id", new { id }, tx);
            if (stockId is not null)
                conn.Execute("UPDATE stock_items SET is_active = 0 WHERE id = @stockId", new { stockId }, tx);
        });
    }

    public void RestoreMenuItem(long id)
    {
        db.InTransaction((conn, tx) =>
        {
            var row = conn.QuerySingleOrDefault<(string Name, long? StockId)>(
                          "SELECT name, sold_as_is_stock_item_id FROM menu_items WHERE id = @id", new { id }, tx);
            if (row.Name is null) throw new UserFacingException("That menu item no longer exists.");
            EnsureUniqueName(conn, tx, "menu_items", row.Name, id, "There is already a menu item called “{0}”.");
            conn.Execute("UPDATE menu_items SET is_active = 1 WHERE id = @id", new { id }, tx);
            if (row.StockId is { } stockId)
            {
                EnsureUniqueName(conn, tx, "stock_items", row.Name, stockId, "There is already a stock item called “{0}”.");
                conn.Execute("UPDATE stock_items SET is_active = 1 WHERE id = @stockId", new { stockId }, tx);
            }
        });
    }

    /// <summary>Saves the order of tiles (first id = first tile). Typically the items of one category.</summary>
    /// <summary>Largest photo accepted. The app resizes photos well below this before saving.</summary>
    public const int MaxPhotoBytes = 2 * 1024 * 1024;

    /// <summary>The item's photo (encoded image bytes), or null if it has none.</summary>
    public byte[]? GetMenuItemPhoto(long menuItemId)
    {
        using var conn = db.Open();
        return conn.QuerySingleOrDefault<byte[]?>(
            "SELECT image FROM menu_item_photos WHERE menu_item_id = @menuItemId", new { menuItemId });
    }

    /// <summary>Sets or replaces the item's photo.</summary>
    public void SetMenuItemPhoto(long menuItemId, byte[] image)
    {
        if (image.Length == 0) throw new UserFacingException("That picture is empty. Please choose another one.");
        if (image.Length > MaxPhotoBytes) throw new UserFacingException("That picture is too big. Please choose a smaller one.");
        db.InTransaction((conn, tx) =>
        {
            var exists = conn.ExecuteScalar<long>("SELECT COUNT(*) FROM menu_items WHERE id = @menuItemId", new { menuItemId }, tx);
            if (exists == 0) throw new UserFacingException("That menu item no longer exists.");
            conn.Execute(
                "INSERT INTO menu_item_photos (menu_item_id, image, updated_at) VALUES (@menuItemId, @image, @now) " +
                "ON CONFLICT (menu_item_id) DO UPDATE SET image = excluded.image, updated_at = excluded.updated_at",
                new { menuItemId, image, now = Now() }, tx);
        });
    }

    /// <summary>Removes the item's photo, if any.</summary>
    public void RemoveMenuItemPhoto(long menuItemId)
    {
        using var conn = db.Open();
        conn.Execute("DELETE FROM menu_item_photos WHERE menu_item_id = @menuItemId", new { menuItemId });
    }

    public void SetMenuItemOrder(IReadOnlyList<long> idsInOrder) => SetOrder("menu_items", idsInOrder);

    // ======================= Helpers =======================

    private static string RequireName(string? name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) throw new UserFacingException("Please type a name.");
        if (trimmed.Length > 60) throw new UserFacingException("That name is too long. Please keep it under 60 letters.");
        return trimmed;
    }

    /// <summary>Names must be unique among active rows (case doesn't matter).</summary>
    private static void EnsureUniqueName(SqliteConnection conn, SqliteTransaction tx, string table, string name, long? exceptId, string message)
    {
        var clash = conn.ExecuteScalar<long>(
            $"SELECT COUNT(*) FROM {table} WHERE is_active = 1 AND name = @name COLLATE NOCASE AND id IS NOT @exceptId",
            new { name, exceptId }, tx) > 0;
        if (clash) throw new UserFacingException(string.Format(System.Globalization.CultureInfo.InvariantCulture, message, name));
    }

    private static void EnsureCategory(SqliteConnection conn, SqliteTransaction tx, long? categoryId)
    {
        if (categoryId is null) return;
        var active = conn.ExecuteScalar<long?>("SELECT is_active FROM categories WHERE id = @categoryId", new { categoryId }, tx);
        if (active != 1) throw new UserFacingException("That category no longer exists. Please pick another one.");
    }

    private void SetOrder(string table, IReadOnlyList<long> idsInOrder) =>
        db.InTransaction((conn, tx) =>
        {
            for (var i = 0; i < idsInOrder.Count; i++)
                conn.Execute($"UPDATE {table} SET sort_order = @i WHERE id = @id", new { i, id = idsInOrder[i] }, tx);
        });
}
