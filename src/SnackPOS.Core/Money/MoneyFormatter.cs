using System.Globalization;

namespace SnackPOS.Core.Money;

/// <summary>
/// THE place money is turned into text and back. Amounts are always integer minor units (centavos).
/// Formatting is fixed ("₱1,234.50") and never follows the PC's regional settings.
/// </summary>
public sealed class MoneyFormatter
{
    private readonly NumberFormatInfo _format;

    public MoneyFormatter(CurrencyInfo currency)
    {
        Currency = currency;
        _format = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        _format.CurrencySymbol = currency.Symbol;
        _format.CurrencyDecimalDigits = currency.Decimals;
        _format.CurrencyDecimalSeparator = ".";
        _format.CurrencyGroupSeparator = ",";
        _format.CurrencyPositivePattern = 0; // ₱1.00
        _format.CurrencyNegativePattern = 1; // -₱1.00
        _format.NumberDecimalSeparator = ".";
        _format.NumberGroupSeparator = ",";
        _format.NumberDecimalDigits = currency.Decimals;
    }

    public CurrencyInfo Currency { get; }

    /// <summary>12345 → "₱123.45".</summary>
    public string Format(long minor) => ToMajor(minor).ToString("C", _format);

    /// <summary>12345 → "123.45" (no symbol), for input boxes.</summary>
    public string FormatPlain(long minor) => ToMajor(minor).ToString("N", _format).Replace(",", "");

    /// <summary>Short form for buttons: 10000 → "₱100", 12345 → "₱123.45".</summary>
    public string FormatShort(long minor) =>
        minor % Currency.MinorPerMajor == 0
            ? (minor < 0 ? "-" : "") + Currency.Symbol + (Math.Abs(minor) / Currency.MinorPerMajor).ToString("#,0", _format)
            : Format(minor);

    /// <summary>
    /// Parses typed amounts: "45", "45.5", "1,234.50", "₱ 20". Rejects negatives, letters and
    /// more decimals than the currency has.
    /// </summary>
    public bool TryParse(string? text, out long minor)
    {
        minor = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var cleaned = text.Replace(Currency.Symbol, "").Replace(",", "").Trim();
        if (cleaned.Length == 0 || cleaned.StartsWith('-') || cleaned.StartsWith('+')) return false;
        if (!decimal.TryParse(cleaned, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var major))
            return false;
        var scaled = major * Currency.MinorPerMajor;
        if (scaled != decimal.Truncate(scaled) || scaled > long.MaxValue / 2) return false;
        minor = (long)scaled;
        return true;
    }

    private decimal ToMajor(long minor) => (decimal)minor / Currency.MinorPerMajor;
}
