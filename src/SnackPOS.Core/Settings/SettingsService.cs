using System.Globalization;
using Dapper;
using SnackPOS.Core.Data;
using SnackPOS.Core.Money;

namespace SnackPOS.Core.Settings;

/// <summary>Shop settings, stored as key/value text in the settings table.</summary>
public sealed class SettingsService(Database db)
{
    public static class Keys
    {
        public const string ShopName = "shop_name";
        public const string CurrencyCode = "currency_code";
        public const string DiscountPercent = "discount_percent";
        public const string PinHash = "admin_pin_hash";
        public const string BackupKeepCount = "backup_keep_count";
        public const string ExtraBackupFolder = "extra_backup_folder";
    }

    public const int DefaultDiscountPercent = 20;
    public const int DefaultBackupKeepCount = 60; // ~a month: one daily + one closing backup per day

    public string? Get(string key)
    {
        using var conn = db.Open();
        return conn.ExecuteScalar<string?>("SELECT value FROM settings WHERE key = @key", new { key });
    }

    public void Set(string key, string? value)
    {
        using var conn = db.Open();
        if (value is null)
            conn.Execute("DELETE FROM settings WHERE key = @key", new { key });
        else
            conn.Execute("INSERT INTO settings (key, value) VALUES (@key, @value) " +
                         "ON CONFLICT (key) DO UPDATE SET value = excluded.value", new { key, value });
    }

    private int GetInt(string key, int fallback) =>
        int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private void SetInt(string key, int value) => Set(key, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Empty until set on the first-run screen.</summary>
    public string ShopName
    {
        get => Get(Keys.ShopName) ?? "";
        set => Set(Keys.ShopName, value.Trim());
    }

    public CurrencyInfo Currency
    {
        get => CurrencyInfo.FromCode(Get(Keys.CurrencyCode));
        set => Set(Keys.CurrencyCode, value.Code);
    }

    public MoneyFormatter CreateMoneyFormatter() => new(Currency);

    /// <summary>Senior Citizen / PWD discount, in percent (20 by law in the Philippines).</summary>
    public int DiscountPercent
    {
        get => GetInt(Keys.DiscountPercent, DefaultDiscountPercent);
        set
        {
            if (value is < 0 or > 100) throw new UserFacingException("The discount must be between 0 and 100 percent.");
            SetInt(Keys.DiscountPercent, value);
        }
    }

    /// <summary>How many automatic backups to keep.</summary>
    public int BackupKeepCount
    {
        get => GetInt(Keys.BackupKeepCount, DefaultBackupKeepCount);
        set
        {
            if (value is < 1 or > 1000) throw new UserFacingException("Please keep between 1 and 1000 backups.");
            SetInt(Keys.BackupKeepCount, value);
        }
    }

    /// <summary>Optional second place (e.g. a USB stick) where each backup is also copied.</summary>
    public string? ExtraBackupFolder
    {
        get => Get(Keys.ExtraBackupFolder) is { Length: > 0 } s ? s : null;
        set => Set(Keys.ExtraBackupFolder, string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    }

    public bool HasPin => Get(Keys.PinHash) is not null;

    public void SetPin(string pin)
    {
        if (!PinHasher.IsValidPin(pin)) throw new UserFacingException("The PIN must be 4 to 8 numbers.");
        Set(Keys.PinHash, PinHasher.Hash(pin));
    }

    /// <summary>True if the PIN is right. If no PIN has been set yet, every PIN is accepted.</summary>
    public bool VerifyPin(string pin) => Get(Keys.PinHash) is not { } hash || PinHasher.Verify(pin, hash);
}
