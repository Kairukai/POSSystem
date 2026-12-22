using System.Globalization;

namespace SnackPOS.Core.Inventory;

/// <summary>How a stock item is counted. Quantities are always stored as whole base units.</summary>
public enum StockUnit
{
    Pieces,
    Grams,
    Milliliters,
}

public static class StockUnits
{
    public static string ToCode(this StockUnit unit) => unit switch
    {
        StockUnit.Pieces => "pcs",
        StockUnit.Grams => "g",
        StockUnit.Milliliters => "ml",
        _ => throw new ArgumentOutOfRangeException(nameof(unit)),
    };

    public static StockUnit FromCode(string code) => code switch
    {
        "pcs" => StockUnit.Pieces,
        "g" => StockUnit.Grams,
        "ml" => StockUnit.Milliliters,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Unknown stock unit."),
    };

    /// <summary>Plain-language name for pickers: "pieces", "grams", "ml".</summary>
    public static string DisplayName(this StockUnit unit) => unit switch
    {
        StockUnit.Pieces => "pieces",
        StockUnit.Grams => "grams",
        StockUnit.Milliliters => "ml",
        _ => unit.ToString(),
    };

    /// <summary>
    /// Human-friendly amount: "12 pcs", "1 pc", "500 g", "1.5 kg", "750 ml", "1.25 L".
    /// </summary>
    public static string FormatQuantity(long quantity, StockUnit unit)
    {
        var inv = CultureInfo.InvariantCulture;
        switch (unit)
        {
            case StockUnit.Pieces:
                return $"{quantity.ToString("#,0", inv)} {(Math.Abs(quantity) == 1 ? "pc" : "pcs")}";
            case StockUnit.Grams:
                return Math.Abs(quantity) >= 1000
                    ? $"{(quantity / 1000m).ToString("#,0.##", inv)} kg"
                    : $"{quantity.ToString(inv)} g";
            case StockUnit.Milliliters:
                return Math.Abs(quantity) >= 1000
                    ? $"{(quantity / 1000m).ToString("#,0.##", inv)} L"
                    : $"{quantity.ToString(inv)} ml";
            default:
                throw new ArgumentOutOfRangeException(nameof(unit));
        }
    }
}
