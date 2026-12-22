using System.Windows;
using System.Windows.Controls;

namespace SnackPOS.App.Infrastructure;

/// <summary>
/// Even grid that picks its own column count: as many columns of at least <see cref="MinItemWidth"/> as fit,
/// so tiles keep a good size on narrow and wide windows. Rows have a fixed <see cref="ItemHeight"/>.
/// </summary>
public sealed class AutoColumnsPanel : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(
        nameof(MinItemWidth), typeof(double), typeof(AutoColumnsPanel),
        new FrameworkPropertyMetadata(220.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ItemHeightProperty = DependencyProperty.Register(
        nameof(ItemHeight), typeof(double), typeof(AutoColumnsPanel),
        new FrameworkPropertyMetadata(150.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(AutoColumnsPanel),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MinColumnsProperty = DependencyProperty.Register(
        nameof(MinColumns), typeof(int), typeof(AutoColumnsPanel),
        new FrameworkPropertyMetadata(2, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public double ItemHeight { get => (double)GetValue(ItemHeightProperty); set => SetValue(ItemHeightProperty, value); }
    public double Spacing { get => (double)GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }
    public int MinColumns { get => (int)GetValue(MinColumnsProperty); set => SetValue(MinColumnsProperty, value); }

    private int ColumnsFor(double width)
    {
        if (double.IsInfinity(width) || width <= 0) return Math.Max(1, MinColumns);
        var cols = (int)Math.Floor((width + Spacing) / (MinItemWidth + Spacing));
        return Math.Max(Math.Max(1, MinColumns), cols);
    }

    private double ItemWidthFor(double width, int cols) =>
        double.IsInfinity(width) ? MinItemWidth : Math.Max(0, (width - Spacing * (cols - 1)) / cols);

    protected override Size MeasureOverride(Size availableSize)
    {
        var cols = ColumnsFor(availableSize.Width);
        var itemWidth = ItemWidthFor(availableSize.Width, cols);
        foreach (UIElement child in InternalChildren)
            child.Measure(new Size(itemWidth, ItemHeight));
        var rows = (int)Math.Ceiling(InternalChildren.Count / (double)cols);
        var width = double.IsInfinity(availableSize.Width) ? cols * itemWidth + (cols - 1) * Spacing : availableSize.Width;
        return new Size(width, rows == 0 ? 0 : rows * ItemHeight + (rows - 1) * Spacing);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var cols = ColumnsFor(finalSize.Width);
        var itemWidth = ItemWidthFor(finalSize.Width, cols);
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var row = i / cols;
            var col = i % cols;
            InternalChildren[i].Arrange(new Rect(col * (itemWidth + Spacing), row * (ItemHeight + Spacing), itemWidth, ItemHeight));
        }
        return finalSize;
    }
}
