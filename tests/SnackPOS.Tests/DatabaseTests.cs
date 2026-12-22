using Dapper;
using Microsoft.Data.Sqlite;
using SnackPOS.Core.Data;
using SnackPOS.Core.Settings;

namespace SnackPOS.Tests;

public class MigratorTests
{
    [Fact]
    public void Migrations_are_embedded_and_numbered()
    {
        Assert.NotEmpty(Migrator.All);
        Assert.Equal(1, Migrator.All[0].Version);
        Assert.Equal(Migrator.All.Count, Migrator.LatestVersion);
    }

    [Fact]
    public void Fresh_database_is_migrated_and_second_run_does_nothing()
    {
        using var shop = new TestShop(); // already migrated once
        var migrator = new Migrator(shop.Db);
        Assert.Equal(Migrator.LatestVersion, migrator.CurrentVersion());
        Assert.Equal(0, migrator.PendingCount());
        Assert.Equal(0, migrator.MigrateToLatest());
    }

    [Fact]
    public void Foreign_keys_are_enforced()
    {
        using var shop = new TestShop();
        using var conn = shop.Db.Open();
        Assert.Throws<SqliteException>(() => conn.Execute(
            "INSERT INTO recipe_lines (size_id, stock_item_id, quantity) VALUES (999, 999, 1)"));
    }

    [Fact]
    public void Database_from_a_newer_app_is_refused()
    {
        using var shop = new TestShop();
        using (var conn = shop.Db.Open())
            conn.Execute("INSERT INTO schema_version (version, applied_at) VALUES (999, 'x')");
        Assert.Throws<InvalidOperationException>(() => new Migrator(shop.Db).MigrateToLatest());
    }
}

public class SettingsTests
{
    [Fact]
    public void Defaults_before_anything_is_set()
    {
        using var shop = new TestShop();
        Assert.Equal("", shop.Settings.ShopName);
        Assert.Equal("PHP", shop.Settings.Currency.Code);
        Assert.Equal(20, shop.Settings.DiscountPercent);
        Assert.Equal(60, shop.Settings.BackupKeepCount);
        Assert.Null(shop.Settings.ExtraBackupFolder);
        Assert.False(shop.Settings.HasPin);
    }

    [Fact]
    public void Values_are_saved()
    {
        using var shop = new TestShop();
        shop.Settings.ShopName = "  Corner Snacks ";
        shop.Settings.DiscountPercent = 15;
        shop.Settings.ExtraBackupFolder = @"E:\Backup";
        shop.Settings.Currency = Core.Money.CurrencyInfo.Usd;
        var reread = new SettingsService(shop.Db);
        Assert.Equal("Corner Snacks", reread.ShopName);
        Assert.Equal(15, reread.DiscountPercent);
        Assert.Equal(@"E:\Backup", reread.ExtraBackupFolder);
        Assert.Equal("USD", reread.Currency.Code);

        reread.ExtraBackupFolder = " ";
        Assert.Null(reread.ExtraBackupFolder);
    }

    [Fact]
    public void Bad_discount_is_refused()
    {
        using var shop = new TestShop();
        Assert.Throws<Core.UserFacingException>(() => shop.Settings.DiscountPercent = 120);
    }

    [Fact]
    public void Pin_is_hashed_and_verified()
    {
        using var shop = new TestShop();
        Assert.True(shop.Settings.VerifyPin("0000")); // no PIN yet: open
        shop.Settings.SetPin("2468");
        Assert.True(shop.Settings.HasPin);
        Assert.True(shop.Settings.VerifyPin("2468"));
        Assert.False(shop.Settings.VerifyPin("1357"));
        Assert.DoesNotContain("2468", shop.Settings.Get(SettingsService.Keys.PinHash));
    }

    [Theory]
    [InlineData("123")]
    [InlineData("123456789")]
    [InlineData("12a4")]
    [InlineData("")]
    public void Bad_pins_are_refused(string pin)
    {
        using var shop = new TestShop();
        Assert.Throws<Core.UserFacingException>(() => shop.Settings.SetPin(pin));
    }

    [Fact]
    public void Garbage_hash_never_verifies()
    {
        Assert.False(PinHasher.Verify("1234", "nonsense"));
        Assert.False(PinHasher.Verify("1234", "v1:abc:def:ghi"));
        Assert.False(PinHasher.Verify("1234", "v1:1000:!!!:!!!"));
    }
}
