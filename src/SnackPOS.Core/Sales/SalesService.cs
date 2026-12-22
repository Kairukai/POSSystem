using System.Globalization;
using Dapper;
using SnackPOS.Core.Data;
using SnackPOS.Core.Inventory;

namespace SnackPOS.Core.Sales;

public enum SaleStatus
{
    Completed,
    Voided,
}

public sealed class SaleLine
{
    public long Id { get; set; }
    public long? SizeId { get; set; }
    public string ItemName { get; set; } = "";
    public string SizeName { get; set; } = "";
    public long UnitPriceMinor { get; set; }
    public int Quantity { get; set; }
    public long LineTotalMinor { get; set; }

    public string DisplayName => SizeName.Length == 0 ? ItemName : $"{ItemName} ({SizeName})";
}

/// <summary>A saved sale: everything needed to show (or later print) it again.</summary>
public sealed class Sale
{
    public long Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateOnly BusinessDate { get; set; }
    public long SubtotalMinor { get; set; }
    public DiscountKind Discount { get; set; }
    public int DiscountPercent { get; set; }
    public long DiscountMinor { get; set; }
    public long TotalMinor { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public long AmountTenderedMinor { get; set; }
    public long ChangeMinor { get; set; }
    public string? PaymentReference { get; set; }
    public SaleStatus Status { get; set; }
    public DateTimeOffset? VoidedAt { get; set; }
    public string? VoidReason { get; set; }
    public int ItemCount { get; set; }
    public List<SaleLine> Lines { get; set; } = [];
}

public sealed class SalesService(Database db, TimeProvider clock)
{
    internal const string DateFormat = "yyyy-MM-dd";

    internal static string DiscountCode(DiscountKind kind) => kind switch
    {
        DiscountKind.Senior => "senior",
        DiscountKind.Pwd => "pwd",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal static string PaymentCode(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "cash",
        PaymentMethod.GCash => "gcash",
        _ => throw new ArgumentOutOfRangeException(nameof(method)),
    };

    /// <summary>
    /// Saves the sale and takes the ingredients out of stock, all in one transaction. Stock is allowed to go
    /// below zero: a sale is never blocked because the recorded count is off.
    /// </summary>
    public Sale CompleteSale(Order order, Payment payment)
    {
        if (order.IsEmpty) throw new UserFacingException("The order is empty.");
        var total = order.TotalMinor;
        long tendered, change;
        string? reference = null;
        if (payment.Method == PaymentMethod.Cash)
        {
            if (payment.AmountTenderedMinor < total) throw new UserFacingException("The cash given is less than the total.");
            tendered = payment.AmountTenderedMinor;
            change = tendered - total;
        }
        else
        {
            tendered = total;
            change = 0;
            reference = string.IsNullOrWhiteSpace(payment.Reference) ? null : payment.Reference.Trim();
        }

        var now = clock.GetLocalNow();
        var saleId = db.InTransaction((conn, tx) =>
        {
            var id = conn.ExecuteScalar<long>(
                "INSERT INTO sales (created_at, business_date, subtotal_minor, discount_kind, discount_percent, discount_minor, " +
                "total_minor, payment_method, amount_tendered_minor, change_minor, payment_reference) " +
                "VALUES (@createdAt, @date, @subtotal, @discountKind, @discountPercent, @discount, @total, @method, @tendered, @change, @reference) " +
                "RETURNING id",
                new
                {
                    createdAt = now.ToString("o"),
                    date = DateOnly.FromDateTime(now.DateTime).ToString(DateFormat, CultureInfo.InvariantCulture),
                    subtotal = order.SubtotalMinor,
                    discountKind = order.Discount == DiscountKind.None ? null : DiscountCode(order.Discount),
                    discountPercent = order.Discount == DiscountKind.None ? 0 : order.DiscountPercent,
                    discount = order.DiscountMinor,
                    total,
                    method = PaymentCode(payment.Method),
                    tendered,
                    change,
                    reference,
                }, tx);

            var used = new Dictionary<long, long>(); // stock item → amount used by this sale
            foreach (var line in order.Lines)
            {
                conn.Execute(
                    "INSERT INTO sale_lines (sale_id, size_id, item_name, size_name, unit_price_minor, quantity, line_total_minor) " +
                    "VALUES (@id, @sizeId, @itemName, @sizeName, @price, @qty, @lineTotal)",
                    new
                    {
                        id, sizeId = line.SizeId, itemName = line.ItemName, sizeName = line.SizeName,
                        price = line.UnitPriceMinor, qty = line.Quantity, lineTotal = line.LineTotalMinor,
                    }, tx);

                var recipe = conn.Query<(long StockItemId, long Quantity)>(
                    "SELECT stock_item_id, quantity FROM recipe_lines WHERE size_id = @sizeId", new { sizeId = line.SizeId }, tx);
                foreach (var r in recipe)
                    used[r.StockItemId] = used.GetValueOrDefault(r.StockItemId) + r.Quantity * line.Quantity;
            }

            foreach (var (stockItemId, amount) in used)
                InventoryService.InsertMovement(conn, tx, stockItemId, -amount, MovementKind.Sale, id, null, now);
            return id;
        });

        return GetSale(saleId);
    }

    /// <summary>Cancels a completed sale (PIN-protected in the UI). Everything it took from stock is put back.</summary>
    public void VoidSale(long saleId, string? reason = null)
    {
        var now = clock.GetLocalNow();
        db.InTransaction((conn, tx) =>
        {
            var status = conn.ExecuteScalar<string?>("SELECT status FROM sales WHERE id = @saleId", new { saleId }, tx)
                         ?? throw new UserFacingException("That sale no longer exists.");
            if (status == "voided") throw new UserFacingException("This sale was already cancelled.");

            conn.Execute("UPDATE sales SET status = 'voided', voided_at = @at, void_reason = @reason WHERE id = @saleId",
                new { saleId, at = now.ToString("o"), reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim() }, tx);

            var taken = conn.Query<(long StockItemId, long Total)>(
                "SELECT stock_item_id, SUM(quantity_delta) FROM stock_movements WHERE sale_id = @saleId AND kind = 'sale' " +
                "GROUP BY stock_item_id", new { saleId }, tx);
            foreach (var t in taken.Where(t => t.Total != 0))
                InventoryService.InsertMovement(conn, tx, t.StockItemId, -t.Total, MovementKind.Void, saleId, reason, now);
        });
    }

    public Sale GetSale(long saleId)
    {
        using var conn = db.Open();
        var sale = conn.QuerySingleOrDefault<SaleRow>(SaleSelect + "WHERE s.id = @saleId", new { saleId })?.ToModel()
                   ?? throw new UserFacingException("That sale no longer exists.");
        sale.Lines = conn.Query<SaleLine>(
            "SELECT id, size_id, item_name, size_name, unit_price_minor, quantity, line_total_minor FROM sale_lines " +
            "WHERE sale_id = @saleId ORDER BY id", new { saleId }).AsList();
        return sale;
    }

    /// <summary>Sales of one day, newest first (without lines; use GetSale for details).</summary>
    public IReadOnlyList<Sale> GetSales(DateOnly date)
    {
        using var conn = db.Open();
        return conn.Query<SaleRow>(SaleSelect + "WHERE s.business_date = @date ORDER BY s.id DESC",
                new { date = date.ToString(DateFormat, CultureInfo.InvariantCulture) })
            .Select(r => r.ToModel()).ToList();
    }

    private const string SaleSelect =
        "SELECT s.id, s.created_at, s.business_date, s.subtotal_minor, s.discount_kind, s.discount_percent, s.discount_minor, " +
        "s.total_minor, s.payment_method, s.amount_tendered_minor, s.change_minor, s.payment_reference, s.status, " +
        "s.voided_at, s.void_reason, " +
        "(SELECT COALESCE(SUM(quantity), 0) FROM sale_lines l WHERE l.sale_id = s.id) AS item_count " +
        "FROM sales s ";

    private sealed class SaleRow
    {
        public long Id { get; set; }
        public string CreatedAt { get; set; } = "";
        public string BusinessDate { get; set; } = "";
        public long SubtotalMinor { get; set; }
        public string? DiscountKind { get; set; }
        public int DiscountPercent { get; set; }
        public long DiscountMinor { get; set; }
        public long TotalMinor { get; set; }
        public string PaymentMethod { get; set; } = "";
        public long AmountTenderedMinor { get; set; }
        public long ChangeMinor { get; set; }
        public string? PaymentReference { get; set; }
        public string Status { get; set; } = "";
        public string? VoidedAt { get; set; }
        public string? VoidReason { get; set; }
        public int ItemCount { get; set; }

        public Sale ToModel() => new()
        {
            Id = Id,
            CreatedAt = DateTimeOffset.Parse(CreatedAt, CultureInfo.InvariantCulture),
            BusinessDate = DateOnly.ParseExact(BusinessDate, DateFormat, CultureInfo.InvariantCulture),
            SubtotalMinor = SubtotalMinor,
            Discount = DiscountKind switch { "senior" => Sales.DiscountKind.Senior, "pwd" => Sales.DiscountKind.Pwd, _ => Sales.DiscountKind.None },
            DiscountPercent = DiscountPercent,
            DiscountMinor = DiscountMinor,
            TotalMinor = TotalMinor,
            PaymentMethod = PaymentMethod == "gcash" ? Sales.PaymentMethod.GCash : Sales.PaymentMethod.Cash,
            AmountTenderedMinor = AmountTenderedMinor,
            ChangeMinor = ChangeMinor,
            PaymentReference = PaymentReference,
            Status = Status == "voided" ? SaleStatus.Voided : SaleStatus.Completed,
            VoidedAt = VoidedAt is null ? null : DateTimeOffset.Parse(VoidedAt, CultureInfo.InvariantCulture),
            VoidReason = VoidReason,
            ItemCount = ItemCount,
        };
    }
}
