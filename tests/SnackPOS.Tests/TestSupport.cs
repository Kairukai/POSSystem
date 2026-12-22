using Microsoft.Data.Sqlite;
using SnackPOS.Core.Catalog;
using SnackPOS.Core.Data;
using SnackPOS.Core.Inventory;
using SnackPOS.Core.Reports;
using SnackPOS.Core.Sales;
using SnackPOS.Core.Settings;

namespace SnackPOS.Tests;

/// <summary>A clock the test controls, in Philippine time (+08:00).</summary>
public sealed class FakeClock : TimeProvider
{
    private static readonly TimeZoneInfo Manila =
        TimeZoneInfo.CreateCustomTimeZone("Test+8", TimeSpan.FromHours(8), "Test+8", "Test+8");

    public FakeClock(DateTimeOffset start) => Now = start.ToUniversalTime();

    public FakeClock() : this(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.FromHours(8))) { }

    public DateTimeOffset Now { get; set; }

    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => Manila;

    public void Advance(TimeSpan by) => Now += by;

    /// <summary>Sets local (+08:00) time.</summary>
    public void SetLocal(int year, int month, int day, int hour = 9, int minute = 0) =>
        Now = new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(8)).ToUniversalTime();
}

/// <summary>A fresh, migrated database in a temp folder, plus all services. Deleted on dispose.</summary>
public sealed class TestShop : IDisposable
{
    public TestShop()
    {
        Folder = Path.Combine(Path.GetTempPath(), "SnackPOS.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        Db = new Database(Path.Combine(Folder, "snackpos.db"));
        Clock = new FakeClock();
        new Migrator(Db).MigrateToLatest();
        Settings = new SettingsService(Db);
        Catalog = new CatalogService(Db, Clock);
        Inventory = new InventoryService(Db, Clock);
        Sales = new SalesService(Db, Clock);
        Reports = new ReportService(Db, Clock);
        Expenses = new ExpenseService(Db, Clock);
    }

    public string Folder { get; }
    public Database Db { get; }
    public FakeClock Clock { get; }
    public SettingsService Settings { get; }
    public CatalogService Catalog { get; }
    public InventoryService Inventory { get; }
    public SalesService Sales { get; }
    public ReportService Reports { get; }
    public ExpenseService Expenses { get; }

    public BackupService CreateBackups(int keep = 30, string? extraFolder = null) =>
        new(Db, Path.Combine(Folder, "Backups"), Clock, () => keep, () => extraFolder);

    // ---- Handy sample data (names/prices are made up) ----

    public long Beans => _beans ??= Catalog.AddStockItem(new StockItemInput("Coffee beans", StockUnit.Grams, 500));
    public long Milk => _milk ??= Catalog.AddStockItem(new StockItemInput("Milk", StockUnit.Milliliters, 1000, "box", 1000));
    public long Cups => _cups ??= Catalog.AddStockItem(new StockItemInput("Cups", StockUnit.Pieces, 20));
    private long? _beans, _milk, _cups;

    /// <summary>Latte with Small (₱100) and Large (₱130) sizes.</summary>
    public MenuItem AddLatte(long? categoryId = null)
    {
        var id = Catalog.AddMenuItem(new MenuItemInput("Latte", categoryId,
        [
            new SizeInput("Small", 100_00, [new(Beans, 18), new(Milk, 200), new(Cups, 1)]),
            new SizeInput("Large", 130_00, [new(Beans, 18), new(Milk, 300), new(Cups, 1)]),
        ]));
        return Catalog.GetMenuItem(id);
    }

    public MenuItem AddChips(long? categoryId = null, long lowStock = 5)
    {
        var id = Catalog.AddMenuItem(MenuItemInput.AsIs("Chips", categoryId, 25_00, lowStock));
        return Catalog.GetMenuItem(id);
    }

    public Order NewOrder() => new(Settings.DiscountPercent);

    public static void Add(Order order, MenuItem item, int sizeIndex = 0, int qty = 1)
    {
        var size = item.Sizes[sizeIndex];
        order.Add(size.Id, item.Name, size.Name, size.PriceMinor, qty);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
