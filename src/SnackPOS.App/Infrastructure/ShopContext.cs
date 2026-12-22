using CommunityToolkit.Mvvm.ComponentModel;
using SnackPOS.App.Services;
using SnackPOS.Core.Catalog;
using SnackPOS.Core.Data;
using SnackPOS.Core.Inventory;
using SnackPOS.Core.Logging;
using SnackPOS.Core.Money;
using SnackPOS.Core.Reports;
using SnackPOS.Core.Sales;
using SnackPOS.Core.Settings;

namespace SnackPOS.App.Infrastructure;

/// <summary>
/// Everything a screen needs: the Core services plus app-wide state (shop name, money format).
/// One instance for the whole app (registered in DI).
/// </summary>
public sealed partial class ShopContext : ObservableObject
{
    public ShopContext(
        Database db, TimeProvider clock, FileLog log, SettingsService settings, CatalogService catalog,
        InventoryService inventory, SalesService sales, ReportService reports, ExpenseService expenses, BackupService backups,
        UpdateService updates)
    {
        Db = db;
        Clock = clock;
        Log = log;
        Settings = settings;
        Catalog = catalog;
        Inventory = inventory;
        Sales = sales;
        Reports = reports;
        Expenses = expenses;
        Backups = backups;
        Updates = updates;
        _money = settings.CreateMoneyFormatter();
        _shopName = settings.ShopName;
    }

    public Database Db { get; }
    public TimeProvider Clock { get; }
    public FileLog Log { get; }
    public SettingsService Settings { get; }
    public CatalogService Catalog { get; }
    public InventoryService Inventory { get; }
    public SalesService Sales { get; }
    public ReportService Reports { get; }
    public ExpenseService Expenses { get; }
    public BackupService Backups { get; }
    public UpdateService Updates { get; }

    /// <summary>THE money formatter. Never format money any other way.</summary>
    [ObservableProperty] private MoneyFormatter _money;

    [ObservableProperty] private string _shopName;

    public DateOnly Today => Reports.Today;

    /// <summary>Re-reads settings after they change (or after a restore).</summary>
    public void ReloadSettings()
    {
        Money = Settings.CreateMoneyFormatter();
        ShopName = Settings.ShopName;
    }
}
