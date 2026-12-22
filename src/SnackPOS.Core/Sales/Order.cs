namespace SnackPOS.Core.Sales;

public enum DiscountKind
{
    None,
    /// <summary>Senior Citizen.</summary>
    Senior,
    /// <summary>Person with disability.</summary>
    Pwd,
}

public enum PaymentMethod
{
    Cash,
    GCash,
}

public sealed class OrderLine
{
    internal OrderLine(long sizeId, string itemName, string sizeName, long unitPriceMinor, int quantity)
    {
        SizeId = sizeId;
        ItemName = itemName;
        SizeName = sizeName;
        UnitPriceMinor = unitPriceMinor;
        Quantity = quantity;
    }

    public long SizeId { get; }
    public string ItemName { get; }
    /// <summary>"" when the item has no sizes.</summary>
    public string SizeName { get; }
    public long UnitPriceMinor { get; }
    public int Quantity { get; internal set; }
    public long LineTotalMinor => UnitPriceMinor * Quantity;

    /// <summary>"Iced Latte (Large)" or "Piattos".</summary>
    public string DisplayName => SizeName.Length == 0 ? ItemName : $"{ItemName} ({SizeName})";
}

/// <summary>
/// The sale being rung up. Pure logic, no database: the sell screen adds and removes lines, then hands the
/// order to <see cref="SalesService.CompleteSale"/>.
/// </summary>
public sealed class Order
{
    public const int MaxQuantityPerLine = 999;

    private readonly List<OrderLine> _lines = [];

    public Order(int discountPercent = 20)
    {
        if (discountPercent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(discountPercent));
        DiscountPercent = discountPercent;
    }

    public IReadOnlyList<OrderLine> Lines => _lines;
    public bool IsEmpty => _lines.Count == 0;
    public int ItemCount => _lines.Sum(l => l.Quantity);

    public DiscountKind Discount { get; set; }
    public int DiscountPercent { get; }

    public long SubtotalMinor => _lines.Sum(l => l.LineTotalMinor);

    /// <summary>Discount rounded to the nearest centavo (half away from zero).</summary>
    public long DiscountMinor => Discount == DiscountKind.None
        ? 0
        : (long)Math.Round(SubtotalMinor * DiscountPercent / 100m, MidpointRounding.AwayFromZero);

    public long TotalMinor => SubtotalMinor - DiscountMinor;

    /// <summary>Adds one (or more) of a size. Tapping the same thing again just bumps the quantity.</summary>
    public OrderLine Add(long sizeId, string itemName, string sizeName, long unitPriceMinor, int quantity = 1)
    {
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity));
        if (unitPriceMinor < 0) throw new ArgumentOutOfRangeException(nameof(unitPriceMinor));
        var line = Find(sizeId);
        if (line is null)
        {
            line = new OrderLine(sizeId, itemName, sizeName, unitPriceMinor, Math.Min(quantity, MaxQuantityPerLine));
            _lines.Add(line);
        }
        else
        {
            line.Quantity = Math.Min(line.Quantity + quantity, MaxQuantityPerLine);
        }
        return line;
    }

    public void Increment(long sizeId)
    {
        var line = Find(sizeId) ?? throw new InvalidOperationException("That item is not in the order.");
        line.Quantity = Math.Min(line.Quantity + 1, MaxQuantityPerLine);
    }

    /// <summary>One less; the line disappears when it reaches zero.</summary>
    public void Decrement(long sizeId)
    {
        var line = Find(sizeId) ?? throw new InvalidOperationException("That item is not in the order.");
        if (line.Quantity <= 1) _lines.Remove(line);
        else line.Quantity--;
    }

    public void SetQuantity(long sizeId, int quantity)
    {
        var line = Find(sizeId) ?? throw new InvalidOperationException("That item is not in the order.");
        if (quantity <= 0) _lines.Remove(line);
        else line.Quantity = Math.Min(quantity, MaxQuantityPerLine);
    }

    public void Remove(long sizeId)
    {
        if (Find(sizeId) is { } line) _lines.Remove(line);
    }

    /// <summary>Start over: empties the order and removes the discount.</summary>
    public void Clear()
    {
        _lines.Clear();
        Discount = DiscountKind.None;
    }

    private OrderLine? Find(long sizeId) => _lines.FirstOrDefault(l => l.SizeId == sizeId);
}

/// <summary>How the customer paid.</summary>
public sealed record Payment(PaymentMethod Method, long AmountTenderedMinor, string? Reference = null)
{
    public static Payment Cash(long amountTenderedMinor) => new(PaymentMethod.Cash, amountTenderedMinor);

    /// <summary>GCash is always the exact amount; the reference number is optional.</summary>
    public static Payment GCash(long totalMinor, string? reference = null) => new(PaymentMethod.GCash, totalMinor, reference);
}
