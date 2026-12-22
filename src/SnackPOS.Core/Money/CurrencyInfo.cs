namespace SnackPOS.Core.Money;

/// <summary>A currency the shop can use. The active one is a setting (see SettingsService.Currency).</summary>
public sealed record CurrencyInfo(string Code, string Symbol, int Decimals, string DisplayName)
{
    public static readonly CurrencyInfo Php = new("PHP", "₱", 2, "Philippine peso");
    public static readonly CurrencyInfo Usd = new("USD", "$", 2, "US dollar");
    public static readonly CurrencyInfo Eur = new("EUR", "€", 2, "Euro");
    public static readonly CurrencyInfo Jpy = new("JPY", "¥", 0, "Japanese yen");

    public static CurrencyInfo Default => Php;

    public static IReadOnlyList<CurrencyInfo> Known { get; } = [Php, Usd, Eur, Jpy];

    public static CurrencyInfo FromCode(string? code) =>
        Known.FirstOrDefault(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase)) ?? Default;

    /// <summary>Minor units per major unit (100 for PHP).</summary>
    public long MinorPerMajor => (long)Math.Pow(10, Decimals);
}
