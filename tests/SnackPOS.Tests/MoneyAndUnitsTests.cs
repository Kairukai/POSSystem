using SnackPOS.Core.Inventory;
using SnackPOS.Core.Money;

namespace SnackPOS.Tests;

public class MoneyFormatterTests
{
    private readonly MoneyFormatter _php = new(CurrencyInfo.Php);

    [Theory]
    [InlineData(0, "₱0.00")]
    [InlineData(5, "₱0.05")]
    [InlineData(123450, "₱1,234.50")]
    [InlineData(100000000, "₱1,000,000.00")]
    [InlineData(-2550, "-₱25.50")]
    public void Formats_pesos(long minor, string expected) => Assert.Equal(expected, _php.Format(minor));

    [Theory]
    [InlineData(10000, "₱100")]
    [InlineData(100000, "₱1,000")]
    [InlineData(12345, "₱123.45")]
    public void Short_format_drops_zero_centavos(long minor, string expected) => Assert.Equal(expected, _php.FormatShort(minor));

    [Fact]
    public void Plain_format_has_no_symbol_or_grouping() => Assert.Equal("1234.50", _php.FormatPlain(123450));

    [Fact]
    public void Formatting_ignores_the_current_culture()
    {
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("₱1,234.50", _php.Format(123450));
            Assert.True(_php.TryParse("1,234.50", out var v));
            Assert.Equal(123450, v);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("45", 4500)]
    [InlineData("45.5", 4550)]
    [InlineData("45.50", 4550)]
    [InlineData(" 1,234.50 ", 123450)]
    [InlineData("₱20", 2000)]
    [InlineData("0", 0)]
    [InlineData(".5", 50)]
    public void Parses_typed_amounts(string text, long expected)
    {
        Assert.True(_php.TryParse(text, out var minor));
        Assert.Equal(expected, minor);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1.234")]
    [InlineData("1e5")]
    public void Rejects_bad_amounts(string? text) => Assert.False(_php.TryParse(text, out _));

    [Fact]
    public void Zero_decimal_currency()
    {
        var yen = new MoneyFormatter(CurrencyInfo.Jpy);
        Assert.Equal("¥1,500", yen.Format(1500));
        Assert.False(yen.TryParse("15.5", out _));
    }

    [Fact]
    public void Unknown_currency_code_falls_back_to_peso()
    {
        Assert.Equal(CurrencyInfo.Php, CurrencyInfo.FromCode("XYZ"));
        Assert.Equal(CurrencyInfo.Php, CurrencyInfo.FromCode(null));
        Assert.Equal(CurrencyInfo.Usd, CurrencyInfo.FromCode("usd"));
    }
}

public class StockUnitTests
{
    [Theory]
    [InlineData(1, StockUnit.Pieces, "1 pc")]
    [InlineData(12, StockUnit.Pieces, "12 pcs")]
    [InlineData(1200, StockUnit.Pieces, "1,200 pcs")]
    [InlineData(500, StockUnit.Grams, "500 g")]
    [InlineData(1500, StockUnit.Grams, "1.5 kg")]
    [InlineData(1000, StockUnit.Grams, "1 kg")]
    [InlineData(750, StockUnit.Milliliters, "750 ml")]
    [InlineData(1250, StockUnit.Milliliters, "1.25 L")]
    [InlineData(-200, StockUnit.Milliliters, "-200 ml")]
    public void Formats_quantities(long qty, StockUnit unit, string expected) =>
        Assert.Equal(expected, StockUnits.FormatQuantity(qty, unit));

    [Theory]
    [InlineData(StockUnit.Pieces)]
    [InlineData(StockUnit.Grams)]
    [InlineData(StockUnit.Milliliters)]
    public void Unit_codes_round_trip(StockUnit unit) => Assert.Equal(unit, StockUnits.FromCode(unit.ToCode()));
}
