using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using SnackPOS.Core.Inventory;
using SnackPOS.Core.Reports;
using SnackPOS.Core.Sales;

namespace SnackPOS.App.Infrastructure.Printing;

/// <summary>
/// A printable report: a title for the preview, and a builder that lays the report out for a given paper width.
/// Narrow paper (receipt printers, 58/80 mm) gets a compact one-column layout automatically.
/// </summary>
public sealed record PrintableReport(string Title, Func<double, FlowDocument> Build);

/// <summary>Builds the printed reports. Always black on white, whatever theme the app uses.</summary>
public static class ReportDocuments
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
    private static readonly Brush Grey = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
    private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC));
    private static readonly Brush Shade = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2));

    /// <summary>Receipt printers are about 2–3 inches wide; anything under ~4.4 inches gets the compact layout.</summary>
    public static bool IsNarrow(double pageWidth) => pageWidth < 420;

    // ======================================================================
    // Sales report (one day = end-of-day report)
    // ======================================================================

    public static PrintableReport SalesReport(ShopContext ctx, DateOnly from, DateOnly to, string rangeName)
    {
        var oneDay = from == to;
        var title = oneDay ? "End-of-day report" : "Sales report";
        return new PrintableReport(title, width =>
        {
            var narrow = IsNarrow(width);
            var m = ctx.Money;
            var s = ctx.Reports.GetSummary(from, to);
            var doc = NewDocument(width);

            AddHeader(doc, ctx, title, oneDay ? LongDate(from) : $"{rangeName}: {ShortDate(from)} – {ShortDate(to)}", narrow);

            // Totals
            AddSection(doc, "Summary", narrow);
            AddKeyValues(doc, narrow,
                ("Total sales", m.Format(s.NetMinor), true),
                ("Number of sales", s.SalesCount.ToString(Inv), false),
                ("Items sold", s.ItemsSold.ToString(Inv), false),
                ("Average sale", s.SalesCount == 0 ? "–" : m.Format(s.NetMinor / s.SalesCount), false),
                ("Sales before discounts", m.Format(s.GrossMinor), false),
                ("Senior/PWD discounts", s.DiscountMinor == 0 ? m.Format(0) : "−" + m.Format(s.DiscountMinor)
                    + (s.DiscountedSalesCount > 0 ? $"  ({s.DiscountedSalesCount})" : ""), false),
                ("Cancelled sales", s.VoidedCount == 0 ? "None" : $"{s.VoidedCount}  ({m.Format(s.VoidedMinor)}, not counted)", false));

            AddSection(doc, "Payments", narrow);
            AddKeyValues(doc, narrow,
                ("Cash", m.Format(s.CashMinor), false),
                ("GCash", m.Format(s.GCashMinor), false),
                ("Total", m.Format(s.NetMinor), true));

            // Cash drawer (end-of-day only, if a count was saved)
            if (oneDay && ctx.Reports.GetLatestCashCount(from) is { } count)
            {
                var diff = count.DifferenceMinor;
                AddSection(doc, "Cash drawer", narrow);
                AddKeyValues(doc, narrow,
                    ("Cash at start of day", m.Format(count.OpeningFloatMinor), false),
                    ("Expected in drawer", m.Format(count.ExpectedMinor), false),
                    ("Counted", m.Format(count.CountedMinor), false),
                    ("Difference", diff == 0 ? "Exact" : diff < 0 ? m.Format(-diff) + " short" : m.Format(diff) + " over", true),
                    ("Counted at", count.CreatedAt.ToLocalTime().ToString("h:mm tt", Inv), false));
            }

            // Day by day (ranges)
            if (!oneDay)
            {
                var days = ctx.Reports.GetDailyTotals(from, to);
                if (days.Count > 0)
                {
                    AddSection(doc, "Day by day", narrow);
                    AddTable(doc, narrow,
                        [("Day", 3, false), ("Sales", 1, true), ("Total", 2, true)],
                        days.Select(d => new[] { d.Date.ToString("ddd d MMM", Inv), d.SalesCount.ToString(Inv), m.Format(d.NetMinor) }),
                        footer: ["Total", s.SalesCount.ToString(Inv), m.Format(s.NetMinor)]);
                }
            }

            // Best sellers
            var best = ctx.Reports.GetBestSellers(from, to, oneDay ? 50 : 20);
            if (best.Count > 0)
            {
                AddSection(doc, oneDay ? "Items sold" : "Best sellers", narrow);
                AddTable(doc, narrow,
                    [("Item", 4, false), ("Qty", 1, true), ("Amount", 2, true)],
                    best.Select(b => new[] { b.DisplayName, b.Quantity.ToString(Inv), m.Format(b.RevenueMinor) }));
            }

            // Every sale (end-of-day only)
            if (oneDay)
            {
                var sales = ctx.Sales.GetSales(from).OrderBy(x => x.Id).ToList();
                if (sales.Count > 0)
                {
                    AddSection(doc, "All sales", narrow);
                    var rows = sales.Select(x =>
                    {
                        var time = x.CreatedAt.ToLocalTime().ToString("h:mm tt", Inv);
                        var pay = x.PaymentMethod == PaymentMethod.GCash ? "GCash" : "Cash";
                        var total = x.Status == SaleStatus.Voided ? "Cancelled" : m.Format(x.TotalMinor);
                        return narrow
                            ? new[] { $"#{x.Id}  {time}", total }
                            : new[] { $"#{x.Id}", time, $"{x.ItemCount}", pay, total };
                    });
                    if (narrow)
                        AddTable(doc, narrow, [("Sale", 3, false), ("Total", 2, true)], rows);
                    else
                        AddTable(doc, narrow, [("Sale", 1, false), ("Time", 2, false), ("Items", 1, true), ("Paid by", 2, false), ("Total", 2, true)], rows);
                }
            }
            else if (s.SalesCount == 0)
            {
                AddParagraph(doc, "No sales in this period.", narrow, Grey);
            }

            if (oneDay) AddSignatures(doc, narrow);
            AddFooter(doc, narrow);
            return doc;
        });
    }

    // ======================================================================
    // End-of-month report: sales, expenses, what is left over
    // ======================================================================

    public static PrintableReport MonthlyReport(ShopContext ctx, DateOnly month)
    {
        var from = ExpenseService.MonthOf(month);
        var to = ExpenseService.EndOfMonth(month);
        const string title = "End-of-month report";
        return new PrintableReport(title, width =>
        {
            var narrow = IsNarrow(width);
            var m = ctx.Money;
            var s = ctx.Reports.GetSummary(from, to);
            var expenses = ctx.Expenses.GetExpenses(from);
            var expenseTotal = expenses.Sum(e => e.AmountMinor);
            var left = s.NetMinor - expenseTotal;
            var days = ctx.Reports.GetDailyTotals(from, to);
            var doc = NewDocument(width);

            AddHeader(doc, ctx, title, from.ToString("MMMM yyyy", Inv), narrow);

            AddSection(doc, "Summary", narrow);
            AddKeyValues(doc, narrow,
                ("Sales", m.Format(s.NetMinor), false),
                ("Expenses", expenseTotal == 0 ? m.Format(0) : "−" + m.Format(expenseTotal), false),
                (left < 0 ? "Short (expenses more than sales)" : "Left over (sales − expenses)", m.Format(Math.Abs(left)), true));

            AddSection(doc, "Sales", narrow);
            AddKeyValues(doc, narrow,
                ("Number of sales", s.SalesCount.ToString("N0", Inv), false),
                ("Items sold", s.ItemsSold.ToString("N0", Inv), false),
                ("Average sale", s.SalesCount == 0 ? "–" : m.Format(s.NetMinor / s.SalesCount), false),
                ("Days open (with sales)", days.Count.ToString(Inv), false),
                ("Average per day open", days.Count == 0 ? "–" : m.Format(s.NetMinor / days.Count), false),
                ("Senior/PWD discounts", s.DiscountMinor == 0 ? m.Format(0) : "−" + m.Format(s.DiscountMinor), false),
                ("Cancelled sales", s.VoidedCount == 0 ? "None" : $"{s.VoidedCount}  ({m.Format(s.VoidedMinor)}, not counted)", false),
                ("Paid in cash", m.Format(s.CashMinor), false),
                ("Paid by GCash", m.Format(s.GCashMinor), false));

            AddSection(doc, "Expenses", narrow);
            if (expenses.Count == 0)
                AddParagraph(doc, "No expenses were entered for this month.", narrow, Grey);
            else
                AddTable(doc, narrow, [("Expense", 4, false), ("Amount", 2, true)],
                    expenses.Select(e => new[] { e.Name, m.Format(e.AmountMinor) }),
                    footer: ["Total", m.Format(expenseTotal)]);

            if (days.Count > 0)
            {
                AddSection(doc, "Day by day", narrow);
                AddTable(doc, narrow,
                    [("Day", 3, false), ("Sales", 1, true), ("Total", 2, true)],
                    days.Select(d => new[] { d.Date.ToString("ddd d MMM", Inv), d.SalesCount.ToString(Inv), m.Format(d.NetMinor) }),
                    footer: ["Total", s.SalesCount.ToString(Inv), m.Format(s.NetMinor)]);
            }

            var best = ctx.Reports.GetBestSellers(from, to, 10);
            if (best.Count > 0)
            {
                AddSection(doc, "Best sellers", narrow);
                AddTable(doc, narrow,
                    [("Item", 4, false), ("Qty", 1, true), ("Amount", 2, true)],
                    best.Select(b => new[] { b.DisplayName, b.Quantity.ToString(Inv), m.Format(b.RevenueMinor) }));
            }

            AddSignatures(doc, narrow, "Prepared by");
            AddFooter(doc, narrow);
            return doc;
        });
    }

    // ======================================================================
    // Stock list / shopping list
    // ======================================================================

    public static PrintableReport StockList(ShopContext ctx, bool lowOnly)
    {
        var title = lowOnly ? "Shopping list" : "Stock list";
        return new PrintableReport(title, width =>
        {
            var narrow = IsNarrow(width);
            var levels = ctx.Inventory.GetStockLevels(lowOnly);
            var doc = NewDocument(width);
            AddHeader(doc, ctx, title, lowOnly ? "Items that are running low" : "Everything you buy and how much is left", narrow);

            if (levels.Count == 0)
            {
                AddParagraph(doc, lowOnly ? "Nothing is running low." : "No stock items yet.", narrow, Grey);
            }
            else
            {
                AddSection(doc, $"{levels.Count} {(levels.Count == 1 ? "item" : "items")}", narrow);
                string Status(StockLevel l) => l.Quantity < 0 ? "Below zero" : l.IsLow ? "Low" : "OK";
                if (narrow)
                    AddTable(doc, narrow, [("Item", 3, false), ("Left", 2, true)],
                        levels.Select(l => new[] { (l.IsLow ? "☐ " : "") + l.Name, l.QuantityText }));
                else
                    AddTable(doc, narrow,
                        [("", 0.4, false), ("Item", 4, false), ("Left now", 2, true), ("Warn below", 2, true), ("Status", 1.5, false)],
                        levels.Select(l => new[]
                        {
                            "☐", l.Name, l.QuantityText,
                            l.LowStockLevel > 0 ? StockUnits.FormatQuantity(l.LowStockLevel, l.Unit) : "–", Status(l),
                        }));
                if (lowOnly) AddParagraph(doc, "Tick each box when you have bought it.", narrow, Grey);
            }
            AddFooter(doc, narrow);
            return doc;
        });
    }

    // ======================================================================
    // Building blocks
    // ======================================================================

    private static FlowDocument NewDocument(double width)
    {
        var narrow = IsNarrow(width);
        return new FlowDocument
        {
            PageWidth = width,
            ColumnWidth = width, // one column
            PagePadding = narrow ? new Thickness(6, 4, 6, 4) : new Thickness(56, 48, 56, 48),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = narrow ? 10 : 12.5,
            Foreground = Ink,
            Background = Brushes.White,
            TextAlignment = TextAlignment.Left,
            LineHeight = double.NaN,
        };
    }

    private static void AddHeader(FlowDocument doc, ShopContext ctx, string title, string subtitle, bool narrow)
    {
        var shop = new Paragraph(new Run(ctx.ShopName))
        {
            FontSize = narrow ? 13 : 22, FontWeight = FontWeights.Bold, Margin = new Thickness(0),
            TextAlignment = narrow ? TextAlignment.Center : TextAlignment.Left,
        };
        doc.Blocks.Add(shop);
        doc.Blocks.Add(new Paragraph(new Run(title))
        {
            FontSize = narrow ? 11 : 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0),
            TextAlignment = narrow ? TextAlignment.Center : TextAlignment.Left,
        });
        doc.Blocks.Add(new Paragraph(new Run(subtitle))
        {
            Foreground = Grey, Margin = new Thickness(0, 2, 0, 0),
            TextAlignment = narrow ? TextAlignment.Center : TextAlignment.Left,
        });
        doc.Blocks.Add(new BlockUIContainerRule(narrow));
    }

    private static void AddSection(FlowDocument doc, string title, bool narrow) =>
        doc.Blocks.Add(new Paragraph(new Run(narrow ? title.ToUpperInvariant() : title))
        {
            FontSize = narrow ? 10 : 14, FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, narrow ? 10 : 22, 0, narrow ? 3 : 8),
        });

    private static void AddParagraph(FlowDocument doc, string text, bool narrow, Brush? colour = null) =>
        doc.Blocks.Add(new Paragraph(new Run(text)) { Foreground = colour ?? Ink, Margin = new Thickness(0, narrow ? 6 : 12, 0, 0) });

    /// <summary>Label on the left, value on the right; bold rows are totals.</summary>
    private static void AddKeyValues(FlowDocument doc, bool narrow, params (string Key, string Value, bool Bold)[] rows)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0) };
        table.Columns.Add(new TableColumn { Width = new GridLength(3, GridUnitType.Star) });
        table.Columns.Add(new TableColumn { Width = new GridLength(2, GridUnitType.Star) });
        var group = new TableRowGroup();
        foreach (var (key, value, bold) in rows)
        {
            var row = new TableRow();
            if (bold && !narrow) row.Background = Shade;
            row.Cells.Add(Cell(key, narrow, bold, TextAlignment.Left, bottomRule: !narrow));
            row.Cells.Add(Cell(value, narrow, bold, TextAlignment.Right, bottomRule: !narrow));
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        doc.Blocks.Add(table);
    }

    /// <summary>A table with a header row; columns are (title, relative width, right-aligned).</summary>
    private static void AddTable(FlowDocument doc, bool narrow, (string Title, double Width, bool Right)[] columns,
        IEnumerable<string[]> rows, string[]? footer = null)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0) };
        foreach (var c in columns)
            table.Columns.Add(new TableColumn { Width = new GridLength(c.Width, GridUnitType.Star) });

        var head = new TableRowGroup();
        var headRow = new TableRow { Background = narrow ? Brushes.White : Shade };
        foreach (var c in columns)
            headRow.Cells.Add(Cell(c.Title, narrow, true, c.Right ? TextAlignment.Right : TextAlignment.Left, bottomRule: true, colour: Grey));
        head.Rows.Add(headRow);
        table.RowGroups.Add(head);

        var body = new TableRowGroup();
        foreach (var r in rows)
        {
            var row = new TableRow();
            for (var i = 0; i < columns.Length; i++)
                row.Cells.Add(Cell(i < r.Length ? r[i] : "", narrow, false, columns[i].Right ? TextAlignment.Right : TextAlignment.Left,
                    bottomRule: !narrow));
            body.Rows.Add(row);
        }
        if (footer is not null)
        {
            var row = new TableRow { Background = narrow ? Brushes.White : Shade };
            for (var i = 0; i < columns.Length; i++)
                row.Cells.Add(Cell(i < footer.Length ? footer[i] : "", narrow, true, columns[i].Right ? TextAlignment.Right : TextAlignment.Left,
                    bottomRule: false, topRule: true));
            body.Rows.Add(row);
        }
        table.RowGroups.Add(body);
        doc.Blocks.Add(table);
    }

    private static TableCell Cell(string text, bool narrow, bool bold, TextAlignment align,
        bool bottomRule = false, bool topRule = false, Brush? colour = null) =>
        new(new Paragraph(new Run(text)) { Margin = new Thickness(0), TextAlignment = align })
        {
            Padding = narrow ? new Thickness(0, 1, 2, 1) : new Thickness(8, 5, 8, 5),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = colour ?? Ink,
            BorderBrush = Rule,
            BorderThickness = new Thickness(0, topRule ? 1 : 0, 0, bottomRule ? 0.75 : 0),
        };

    private static void AddSignatures(FlowDocument doc, bool narrow, string first = "Counted by")
    {
        var p = new Paragraph { Margin = new Thickness(0, narrow ? 18 : 40, 0, 0) };
        p.Inlines.Add(new Run($"{first}: ________________________"));
        p.Inlines.Add(new LineBreak());
        p.Inlines.Add(new LineBreak());
        p.Inlines.Add(new Run("Checked by: ________________________"));
        doc.Blocks.Add(p);
    }

    private static void AddFooter(FlowDocument doc, bool narrow) =>
        doc.Blocks.Add(new Paragraph(new Run($"Printed {DateTime.Now.ToString("ddd d MMM yyyy, h:mm tt", Inv)} · SnackPOS"))
        {
            Foreground = Grey, FontSize = narrow ? 8 : 10, Margin = new Thickness(0, narrow ? 10 : 28, 0, 0),
            TextAlignment = narrow ? TextAlignment.Center : TextAlignment.Left,
        });

    private static string LongDate(DateOnly d) => d.ToString("dddd, d MMMM yyyy", Inv);
    private static string ShortDate(DateOnly d) => d.ToString("d MMM yyyy", Inv);

    /// <summary>A thin horizontal line under the header.</summary>
    private sealed class BlockUIContainerRule : BlockUIContainer
    {
        public BlockUIContainerRule(bool narrow)
        {
            Margin = new Thickness(0, narrow ? 6 : 14, 0, 0);
            Child = new System.Windows.Controls.Border { Height = narrow ? 1 : 2, Background = narrow ? Grey : Ink };
        }
    }
}
