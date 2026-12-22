using SnackPOS.Core;
using SnackPOS.Core.Data;
using SnackPOS.Core.Sales;

namespace SnackPOS.Tests;

public class BackupTests
{
    [Fact]
    public void Backup_is_a_working_copy_of_the_database()
    {
        using var shop = new TestShop();
        shop.Settings.ShopName = "Test Shop";
        var backups = shop.CreateBackups();
        var info = backups.BackupNow("manual");

        Assert.True(File.Exists(info.FilePath));
        Assert.Equal("manual", info.Reason);
        Assert.Equal(new DateTime(2026, 12, 22, 9, 0, 0), info.CreatedAt);
        var copy = new Core.Settings.SettingsService(new Database(info.FilePath));
        Assert.Equal("Test Shop", copy.ShopName);
    }

    [Fact]
    public void Daily_backup_only_once_per_day()
    {
        using var shop = new TestShop();
        var backups = shop.CreateBackups();
        Assert.NotNull(backups.EnsureDailyBackup());
        shop.Clock.Advance(TimeSpan.FromHours(3));
        Assert.Null(backups.EnsureDailyBackup());
        shop.Clock.SetLocal(2026, 12, 23);
        Assert.NotNull(backups.EnsureDailyBackup());
        Assert.Equal(2, backups.ListBackups().Count);
    }

    [Fact]
    public void Two_backups_in_the_same_second_get_different_names()
    {
        using var shop = new TestShop();
        var backups = shop.CreateBackups();
        var a = backups.BackupNow("manual");
        var b = backups.BackupNow("manual");
        Assert.NotEqual(a.FilePath, b.FilePath);
    }

    [Fact]
    public void Closing_backup_replaces_earlier_closing_backups_of_the_same_day()
    {
        using var shop = new TestShop();
        var backups = shop.CreateBackups();
        backups.EnsureDailyBackup();
        backups.BackupOnClose();
        shop.Clock.Advance(TimeSpan.FromHours(2));
        var last = backups.BackupOnClose()!;
        shop.Clock.SetLocal(2026, 12, 23);
        backups.BackupOnClose();

        var all = backups.ListBackups();
        Assert.Equal(3, all.Count); // daily (22nd), closing (22nd, latest only), closing (23rd)
        Assert.Contains(all, b => b.FilePath == last.FilePath);
        Assert.Single(all, b => b.Reason == "daily");
    }

    [Fact]
    public void Old_backups_are_pruned()
    {
        using var shop = new TestShop();
        var backups = shop.CreateBackups(keep: 3);
        for (var i = 0; i < 5; i++)
        {
            backups.BackupNow("daily");
            shop.Clock.Advance(TimeSpan.FromDays(1));
        }
        var left = backups.ListBackups();
        Assert.Equal(3, left.Count);
        Assert.Equal(new DateTime(2026, 12, 26, 9, 0, 0), left[0].CreatedAt); // newest first
        Assert.Equal(new DateTime(2026, 12, 24, 9, 0, 0), left[2].CreatedAt);
    }

    [Fact]
    public void Backups_are_also_copied_to_the_extra_folder_and_a_missing_one_is_ignored()
    {
        using var shop = new TestShop();
        var usb = Path.Combine(shop.Folder, "usb");
        Directory.CreateDirectory(usb);
        var info = shop.CreateBackups(extraFolder: usb).BackupNow("manual");
        Assert.True(File.Exists(Path.Combine(usb, info.FileName)));

        var missing = shop.CreateBackups(extraFolder: Path.Combine(shop.Folder, "unplugged"));
        missing.BackupNow("manual"); // must not throw
    }

    [Fact]
    public void Restore_brings_back_old_data_and_keeps_a_copy_of_what_was_replaced()
    {
        using var shop = new TestShop();
        var chips = shop.AddChips();
        var backups = shop.CreateBackups();
        var before = backups.BackupNow("manual");

        var order = shop.NewOrder();
        TestShop.Add(order, chips);
        shop.Sales.CompleteSale(order, Payment.Cash(25_00));
        Assert.Single(shop.Sales.GetSales(shop.Reports.Today));

        shop.Clock.Advance(TimeSpan.FromMinutes(1));
        backups.Restore(before.FilePath);
        Assert.Empty(shop.Sales.GetSales(shop.Reports.Today));
        Assert.Contains(backups.ListBackups(), b => b.Reason == "before-restore");
    }

    [Fact]
    public void Restoring_a_backup_from_an_older_version_brings_it_up_to_date()
    {
        using var shop = new TestShop();
        // A backup made by version 1 of the schema (before photos and expenses existed).
        var oldPath = Path.Combine(shop.Folder, "snackpos-20261201-090000-daily.db");
        new Migrator(new Database(oldPath), [Migrator.All[0]]).MigrateToLatest();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        shop.CreateBackups().Restore(oldPath);

        Assert.Equal(Migrator.LatestVersion, new Migrator(shop.Db).CurrentVersion());
        Assert.Empty(shop.Catalog.GetMenuItems());               // reads the photos table
        Assert.Empty(shop.Expenses.GetExpenses(shop.Reports.Today)); // expenses table exists
    }

    [Fact]
    public void Backup_from_a_newer_version_is_refused()
    {
        using var shop = new TestShop();
        var newerPath = Path.Combine(shop.Folder, "snackpos-20261201-090000-daily.db");
        new Migrator(new Database(newerPath), [.. Migrator.All,
            new Migrator.Migration(Migrator.LatestVersion + 1, "future", "CREATE TABLE future (id INTEGER);")]).MigrateToLatest();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var ex = Assert.Throws<UserFacingException>(() => shop.CreateBackups().Restore(newerPath));
        Assert.Contains("newer version", ex.Message);
        Assert.Equal(Migrator.LatestVersion, new Migrator(shop.Db).CurrentVersion()); // current data untouched
    }

    [Fact]
    public void Damaged_backup_is_refused()
    {
        using var shop = new TestShop();
        var bad = Path.Combine(shop.Folder, "snackpos-20261222-090000-bad.db");
        File.WriteAllText(bad, "this is not a database");
        Assert.ThrowsAny<Exception>(() => shop.CreateBackups().Restore(bad));
        Assert.Throws<UserFacingException>(() => shop.CreateBackups().Restore(Path.Combine(shop.Folder, "nope.db")));
    }

    [Fact]
    public void Startup_creates_database_and_daily_backup_and_backs_up_before_migrating()
    {
        var folder = Path.Combine(Path.GetTempPath(), "SnackPOS.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new FakeClock();
            var db = new Database(Path.Combine(folder, "data", "snackpos.db"));
            var backups = new BackupService(db, Path.Combine(folder, "Backups"), clock);

            DataStartup.Run(db, backups);
            Assert.Equal(Migrator.LatestVersion, new Migrator(db).CurrentVersion());
            Assert.Equal("daily", Assert.Single(backups.ListBackups()).Reason);

            // Pretend the app was updated and brings a new migration.
            var newer = new Migrator(db, [.. Migrator.All,
                new Migrator.Migration(Migrator.LatestVersion + 1, "test", "CREATE TABLE test_extra (id INTEGER);")]);
            clock.Advance(TimeSpan.FromMinutes(1));
            DataStartup.Run(db, backups, migrator: newer);
            Assert.Equal(Migrator.LatestVersion + 1, newer.CurrentVersion());
            var reasons = backups.ListBackups().Select(b => b.Reason).ToList();
            Assert.Contains("before-update", reasons);
            Assert.Equal(2, reasons.Count); // no second daily backup on the same day

            // The old app now refuses the newer database instead of damaging it.
            Assert.Throws<InvalidOperationException>(() => new Migrator(db).MigrateToLatest());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }
}
