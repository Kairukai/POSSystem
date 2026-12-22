using Dapper;
using Microsoft.Data.Sqlite;
using SnackPOS.Core.Data;

namespace SnackPOS.Core.Inventory;

public sealed class StockLevel
{
    public long StockItemId { get; set; }
    public string Name { get; set; } = "";
    public StockUnit Unit { get; set; }
    public string? PackName { get; set; }
    public long? PackSize { get; set; }
    public long LowStockLevel { get; set; }
    /// <summary>Current amount in base units. Can be negative if sales went past the last count.</summary>
    public long Quantity { get; set; }
    public bool IsSoldAsIs { get; set; }

    public bool IsLow => Quantity <= LowStockLevel;
    public string QuantityText => StockUnits.FormatQuantity(Quantity, Unit);
}

public enum MovementKind
{
    Sale,
    Void,
    Restock,
    Count,
    Adjustment,
}

public sealed class StockMovement
{
    public long Id { get; set; }
    public long StockItemId { get; set; }
    public long QuantityDelta { get; set; }
    public MovementKind Kind { get; set; }
    public long? SaleId { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>How much of a menu size can still be made, judging by recorded stock.</summary>
public sealed record SizeStockStatus(long SizeId, long? ServingsLeft, bool AnyIngredientLow, IReadOnlyList<string> LowIngredients);

/// <summary>
/// Stock levels and every change to them. Current stock is the sum of all movements, so nothing is ever
/// overwritten and the history explains every number.
/// </summary>
public sealed class InventoryService(Database db, TimeProvider clock)
{
    internal static string KindCode(MovementKind kind) => kind.ToString().ToLowerInvariant();

    private sealed class LevelRow
    {
        public long StockItemId { get; set; }
        public string Name { get; set; } = "";
        public string UnitCode { get; set; } = "";
        public string? PackName { get; set; }
        public long? PackSize { get; set; }
        public long LowStockLevel { get; set; }
        public long Quantity { get; set; }
        public bool IsSoldAsIs { get; set; }
    }

    /// <summary>Stock levels of all active stock items, by name.</summary>
    public IReadOnlyList<StockLevel> GetStockLevels(bool lowOnly = false)
    {
        using var conn = db.Open();
        var rows = conn.Query<LevelRow>(
            "SELECT s.id AS stock_item_id, s.name, s.unit AS unit_code, s.pack_name, s.pack_size, s.low_stock_level, " +
            "COALESCE((SELECT SUM(quantity_delta) FROM stock_movements mv WHERE mv.stock_item_id = s.id), 0) AS quantity, " +
            "EXISTS (SELECT 1 FROM menu_items m WHERE m.sold_as_is_stock_item_id = s.id) AS is_sold_as_is " +
            "FROM stock_items s WHERE s.is_active = 1 ORDER BY s.name COLLATE NOCASE");
        var levels = rows.Select(r => new StockLevel
        {
            StockItemId = r.StockItemId, Name = r.Name, Unit = StockUnits.FromCode(r.UnitCode), PackName = r.PackName,
            PackSize = r.PackSize, LowStockLevel = r.LowStockLevel, Quantity = r.Quantity, IsSoldAsIs = r.IsSoldAsIs,
        });
        return (lowOnly ? levels.Where(l => l.IsLow) : levels).ToList();
    }

    public long GetQuantity(long stockItemId)
    {
        using var conn = db.Open();
        return conn.ExecuteScalar<long>(
            "SELECT COALESCE(SUM(quantity_delta), 0) FROM stock_movements WHERE stock_item_id = @stockItemId", new { stockItemId });
    }

    /// <summary>Adds bought stock. <paramref name="quantity"/> is in base units (use PacksToQuantity for packs).</summary>
    public void Restock(long stockItemId, long quantity, string? note = null)
    {
        if (quantity <= 0) throw new UserFacingException("Please type how much you bought.");
        AddMovement(stockItemId, quantity, MovementKind.Restock, note);
    }

    /// <summary>Restock by packs: 3 boxes of 1000 ml → 3000 ml.</summary>
    public void RestockPacks(long stockItemId, long packs, string? note = null)
    {
        using (var conn = db.Open())
        {
            var packSize = conn.ExecuteScalar<long?>("SELECT pack_size FROM stock_items WHERE id = @stockItemId", new { stockItemId });
            if (packSize is null) throw new UserFacingException("This item has no pack size. Please type the amount instead.");
            if (packs <= 0) throw new UserFacingException("Please type how many you bought.");
            Restock(stockItemId, checked(packs * packSize.Value), note);
        }
    }

    /// <summary>
    /// Records what is really on the shelf. The difference from the recorded amount is saved as a "count"
    /// movement. Returns the difference (negative = less than recorded).
    /// </summary>
    public long RecordCount(long stockItemId, long actualQuantity, string? note = null)
    {
        if (actualQuantity < 0) throw new UserFacingException("The amount on the shelf can't be below zero.");
        return db.InTransaction((conn, tx) =>
        {
            EnsureActive(conn, tx, stockItemId);
            var current = conn.ExecuteScalar<long>(
                "SELECT COALESCE(SUM(quantity_delta), 0) FROM stock_movements WHERE stock_item_id = @stockItemId",
                new { stockItemId }, tx);
            var delta = actualQuantity - current;
            if (delta != 0) Insert(conn, tx, stockItemId, delta, MovementKind.Count, null, note);
            return delta;
        });
    }

    /// <summary>A manual change with a reason, e.g. -200 ml "spilled", -3 pcs "expired".</summary>
    public void Adjust(long stockItemId, long delta, string? note = null)
    {
        if (delta == 0) throw new UserFacingException("Please type an amount.");
        AddMovement(stockItemId, delta, MovementKind.Adjustment, note);
    }

    public IReadOnlyList<StockMovement> GetMovements(long stockItemId, int limit = 200)
    {
        using var conn = db.Open();
        return conn.Query<(long Id, long StockItemId, long QuantityDelta, string Kind, long? SaleId, string? Note, string CreatedAt)>(
                "SELECT id, stock_item_id, quantity_delta, kind, sale_id, note, created_at FROM stock_movements " +
                "WHERE stock_item_id = @stockItemId ORDER BY id DESC LIMIT @limit", new { stockItemId, limit })
            .Select(r => new StockMovement
            {
                Id = r.Id, StockItemId = r.StockItemId, QuantityDelta = r.QuantityDelta,
                Kind = Enum.Parse<MovementKind>(r.Kind, ignoreCase: true), SaleId = r.SaleId, Note = r.Note,
                CreatedAt = DateTimeOffset.Parse(r.CreatedAt, System.Globalization.CultureInfo.InvariantCulture),
            }).ToList();
    }

    /// <summary>
    /// For each active menu size with a recipe: how many servings the recorded stock allows, and which
    /// ingredients are low. Used for the tile badges ("Only 3 left", "Low: Milk").
    /// </summary>
    public IReadOnlyDictionary<long, SizeStockStatus> GetSizeStockStatus()
    {
        var levels = GetStockLevels().ToDictionary(l => l.StockItemId);
        using var conn = db.Open();
        var lines = conn.Query<(long SizeId, long StockItemId, long Quantity)>(
            "SELECT r.size_id, r.stock_item_id, r.quantity FROM recipe_lines r " +
            "JOIN menu_item_sizes z ON z.id = r.size_id AND z.is_active = 1");
        var result = new Dictionary<long, SizeStockStatus>();
        foreach (var group in lines.GroupBy(l => l.SizeId))
        {
            long? servings = null;
            var low = new List<string>();
            foreach (var line in group)
            {
                if (!levels.TryGetValue(line.StockItemId, out var level)) continue;
                var canMake = Math.Max(0, level.Quantity) / line.Quantity;
                servings = servings is null ? canMake : Math.Min(servings.Value, canMake);
                if (level.IsLow) low.Add(level.Name);
            }
            result[group.Key] = new SizeStockStatus(group.Key, servings, low.Count > 0, low);
        }
        return result;
    }

    private void AddMovement(long stockItemId, long delta, MovementKind kind, string? note) =>
        db.InTransaction((conn, tx) =>
        {
            EnsureActive(conn, tx, stockItemId);
            Insert(conn, tx, stockItemId, delta, kind, null, note);
        });

    private void Insert(SqliteConnection conn, SqliteTransaction tx,
        long stockItemId, long delta, MovementKind kind, long? saleId, string? note) =>
        InsertMovement(conn, tx, stockItemId, delta, kind, saleId, note, clock.GetLocalNow());

    internal static void InsertMovement(SqliteConnection conn, SqliteTransaction tx,
        long stockItemId, long delta, MovementKind kind, long? saleId, string? note, DateTimeOffset at) =>
        conn.Execute(
            "INSERT INTO stock_movements (stock_item_id, quantity_delta, kind, sale_id, note, created_at) " +
            "VALUES (@stockItemId, @delta, @kind, @saleId, @note, @at)",
            new { stockItemId, delta, kind = KindCode(kind), saleId, note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), at = at.ToString("o") },
            tx);

    private static void EnsureActive(SqliteConnection conn, SqliteTransaction tx, long stockItemId)
    {
        var active = conn.ExecuteScalar<long?>("SELECT is_active FROM stock_items WHERE id = @stockItemId", new { stockItemId }, tx);
        if (active != 1) throw new UserFacingException("That stock item no longer exists.");
    }
}
