using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;
using SnackPOS.Core.Catalog;
using SnackPOS.Core.Inventory;
using SnackPOS.Core.Sales;

namespace SnackPOS.App.ViewModels;

/// <summary>The main screen: category pills, product tiles, the current order, Pay.</summary>
public sealed partial class SellViewModel : PageViewModel
{

    private readonly DispatcherTimer _clockTimer;
    private Order _order;
    private List<TileViewModel> _allTiles = [];

    public SellViewModel(ShopContext ctx, ShellViewModel shell) : base(ctx, shell)
    {
        _order = new Order(ctx.Settings.DiscountPercent);
        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _clockTimer.Tick += (_, _) => UpdateClock();
        _clockTimer.Start();
        UpdateClock();
    }

    public override string Title => "Sell";

    public ObservableCollection<CategoryPillViewModel> Categories { get; } = [];
    public ObservableCollection<TileViewModel> Tiles { get; } = [];
    public ObservableCollection<OrderLineViewModel> Lines { get; } = [];

    [ObservableProperty] private CategoryPillViewModel? _selectedCategory;
    [ObservableProperty] private string _dateText = "";
    [ObservableProperty] private string _timeText = "";
    [ObservableProperty] private bool _isMenuEmpty;

    public bool HasOrder => !_order.IsEmpty;
    public bool IsOrderEmpty => _order.IsEmpty;
    public string SubtotalText => Money(_order.SubtotalMinor);
    public string DiscountText => "−" + Money(_order.DiscountMinor);
    public string TotalText => Money(_order.TotalMinor);
    public bool HasDiscount => _order.Discount != DiscountKind.None;
    public bool IsSenior => _order.Discount == DiscountKind.Senior;
    public bool IsPwd => _order.Discount == DiscountKind.Pwd;
    public string DiscountLabel => _order.Discount switch
    {
        DiscountKind.Senior => $"Senior discount ({_order.DiscountPercent}%)",
        DiscountKind.Pwd => $"PWD discount ({_order.DiscountPercent}%)",
        _ => "",
    };
    public string ItemCountText => _order.ItemCount == 1 ? "1 item" : $"{_order.ItemCount} items";
    public string ShopName => Ctx.ShopName;
    public string ShopInitial => string.IsNullOrWhiteSpace(Ctx.ShopName) ? "S" : Ctx.ShopName.Trim()[..1].ToUpperInvariant();

    public override void OnShown()
    {
        OnPropertyChanged(nameof(ShopName));
        OnPropertyChanged(nameof(ShopInitial));
        // A changed discount % applies to the next order (never silently changes one in progress).
        if (_order.IsEmpty && _order.DiscountPercent != Ctx.Settings.DiscountPercent)
            _order = new Order(Ctx.Settings.DiscountPercent);
        LoadMenu();
        RefreshOrder();
    }

    private void UpdateClock()
    {
        var now = Ctx.Clock.GetLocalNow();
        DateText = now.ToString("dddd, d MMMM", System.Globalization.CultureInfo.InvariantCulture);
        TimeText = now.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
    }

    // ---------- Menu ----------

    private void LoadMenu()
    {
        IReadOnlyList<Category> categories = [];
        IReadOnlyList<MenuItem> items = [];
        IReadOnlyDictionary<long, SizeStockStatus> stock = new Dictionary<long, SizeStockStatus>();
        if (!Try(() =>
            {
                categories = Ctx.Catalog.GetCategories();
                items = Ctx.Catalog.GetMenuItems().Where(i => i.Sizes.Count > 0).ToList();
                stock = Ctx.Inventory.GetSizeStockStatus();
            }, "load the menu"))
            return;

        // Tile colours come from the active theme: one colour per category, in category order.
        var tintByCategory = categories.Select((c, i) => (c.Id, Tint: ThemeManager.TileBrush(i)))
            .ToDictionary(x => x.Id, x => x.Tint);
        _allTiles = items.Select(i => new TileViewModel(i,
            i.CategoryId is { } cid && tintByCategory.TryGetValue(cid, out var t) ? t : ThemeManager.PlainTileBrush(),
            PriceText(i), Badge(i, stock), Photos.For(i, Ctx.Catalog))).ToList();

        var previous = SelectedCategory?.CategoryId;
        Categories.Clear();
        Categories.Add(new CategoryPillViewModel(null, "All"));
        foreach (var c in categories.Where(c => items.Any(i => i.CategoryId == c.Id)))
            Categories.Add(new CategoryPillViewModel(c.Id, c.Name));
        if (items.Any(i => i.CategoryId is null) && Categories.Count > 1)
            Categories.Add(new CategoryPillViewModel(-1, "Other"));
        SelectedCategory = Categories.FirstOrDefault(c => c.CategoryId == previous) ?? Categories[0];
        IsMenuEmpty = _allTiles.Count == 0;
        ShowTiles();
    }

    partial void OnSelectedCategoryChanged(CategoryPillViewModel? value)
    {
        foreach (var c in Categories) c.IsSelected = c == value;
        ShowTiles();
    }

    [RelayCommand]
    private void SelectCategory(CategoryPillViewModel pill) => SelectedCategory = pill;

    private void ShowTiles()
    {
        Tiles.Clear();
        var id = SelectedCategory?.CategoryId;
        foreach (var t in _allTiles.Where(t => id is null || (id == -1 ? t.Item.CategoryId is null : t.Item.CategoryId == id)))
            Tiles.Add(t);
    }

    private string PriceText(MenuItem item)
    {
        var min = item.Sizes.Min(s => s.PriceMinor);
        var max = item.Sizes.Max(s => s.PriceMinor);
        return min == max ? Ctx.Money.FormatShort(min) : $"{Ctx.Money.FormatShort(min)} – {Ctx.Money.FormatShort(max)}";
    }

    private static string? Badge(MenuItem item, IReadOnlyDictionary<long, SizeStockStatus> stock)
    {
        var statuses = item.Sizes.Select(s => stock.GetValueOrDefault(s.Id)).OfType<SizeStockStatus>().ToList();
        if (statuses.Count == 0) return null;
        if (statuses.All(s => s.ServingsLeft == 0)) return "Out of stock";
        if (!statuses.Any(s => s.AnyIngredientLow)) return null;
        if (item.IsSoldAsIs) return $"Only {statuses[0].ServingsLeft} left";
        var low = statuses.SelectMany(s => s.LowIngredients).Distinct().Take(2);
        return "Low: " + string.Join(", ", low);
    }

    // ---------- Order ----------

    [RelayCommand]
    private async Task TapTile(TileViewModel tile)
    {
        var item = tile.Item;
        MenuItemSize? size = item.Sizes[0];
        if (item.HasSizes)
        {
            size = await Shell.ShowDialog(new SizePickerViewModel(item, Ctx.Money)) as MenuItemSize;
            if (size is null) return;
        }
        _order.Add(size.Id, item.Name, size.Name, size.PriceMinor);
        RefreshOrder();
    }

    [RelayCommand]
    private void Increment(OrderLineViewModel line)
    {
        _order.Increment(line.SizeId);
        RefreshOrder();
    }

    [RelayCommand]
    private void Decrement(OrderLineViewModel line)
    {
        _order.Decrement(line.SizeId);
        RefreshOrder();
    }

    [RelayCommand]
    private void Remove(OrderLineViewModel line)
    {
        _order.Remove(line.SizeId);
        RefreshOrder();
    }

    [RelayCommand]
    private void ToggleSenior() => SetDiscount(_order.Discount == DiscountKind.Senior ? DiscountKind.None : DiscountKind.Senior);

    [RelayCommand]
    private void TogglePwd() => SetDiscount(_order.Discount == DiscountKind.Pwd ? DiscountKind.None : DiscountKind.Pwd);

    private void SetDiscount(DiscountKind kind)
    {
        _order.Discount = kind;
        RefreshOrder();
    }

    [RelayCommand]
    private async Task StartOver()
    {
        if (_order.IsEmpty) return;
        if (!await Shell.Confirm("Clear this order?", "All items in the current order will be removed.", "Clear order", "Keep it"))
            return;
        _order.Clear();
        RefreshOrder();
    }

    [RelayCommand]
    private async Task Pay()
    {
        if (_order.IsEmpty) return;
        var pay = new PayViewModel(Ctx, Shell, _order);
        if (await Shell.ShowDialog(pay) is not Sale sale) return;

        Shell.ShowToast(sale.PaymentMethod == PaymentMethod.Cash && sale.ChangeMinor > 0
            ? $"Sale saved. Change: {Money(sale.ChangeMinor)}"
            : "Sale saved. Stock updated.");
        _order = new Order(Ctx.Settings.DiscountPercent);
        LoadMenu(); // stock badges changed
        RefreshOrder();
    }

    /// <summary>Drops the current order (after a restore, the items in it may no longer exist).</summary>
    public void ResetOrder()
    {
        _order = new Order(Ctx.Settings.DiscountPercent);
        RefreshOrder();
    }

    private void RefreshOrder()
    {
        Lines.Clear();
        foreach (var l in _order.Lines)
            Lines.Add(new OrderLineViewModel(l.SizeId, l.DisplayName, l.Quantity, Money(l.UnitPriceMinor), Money(l.LineTotalMinor)));
        foreach (var name in new[]
                 {
                     nameof(HasOrder), nameof(IsOrderEmpty), nameof(SubtotalText), nameof(DiscountText), nameof(TotalText),
                     nameof(HasDiscount), nameof(IsSenior), nameof(IsPwd), nameof(DiscountLabel), nameof(ItemCountText),
                 })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void OpenMore() => Shell.OpenMoreCommand.Execute(null);
}

public sealed partial class CategoryPillViewModel(long? categoryId, string name) : ObservableObject
{
    /// <summary>null = All, -1 = items without a category.</summary>
    public long? CategoryId { get; } = categoryId;
    public string Name { get; } = name;
    [ObservableProperty] private bool _isSelected;
}

public sealed class TileViewModel(MenuItem item, Brush background, string priceText, string? badge, ImageSource? photo)
{
    public ImageSource? Photo { get; } = photo;
    public Brush? PhotoBrush { get; } = Photos.ToBrush(photo);
    public bool HasPhoto => Photo is not null;
    public bool HasNoPhoto => Photo is null;
    public MenuItem Item { get; } = item;
    public string Name => Item.Name;
    public string PriceText { get; } = priceText;
    public string? Badge { get; } = badge;
    public bool HasBadge => Badge is not null;
    public bool HasSizes => Item.HasSizes;
    public string SizesText => string.Join(" · ", Item.Sizes.Select(s => s.Name));

    /// <summary>Two-letter badge for the tile: "Brewed Coffee" → "BC", "Mocha" → "Mo".</summary>
    public string Initials
    {
        get
        {
            var words = Item.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(w => char.IsLetterOrDigit(w[0])).ToArray();
            if (words.Length == 0) return "•";
            if (words.Length == 1) return words[0].Length == 1 ? words[0].ToUpperInvariant()
                : char.ToUpperInvariant(words[0][0]) + words[0][1..2].ToLowerInvariant();
            return string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[1][0]));
        }
    }
    public Brush Background { get; } = background;
}

public sealed class OrderLineViewModel(long sizeId, string name, int quantity, string unitPriceText, string lineTotalText)
{
    public long SizeId { get; } = sizeId;
    public string Name { get; } = name;
    public int Quantity { get; } = quantity;
    public string UnitPriceText { get; } = unitPriceText;
    public string LineTotalText { get; } = lineTotalText;
}

/// <summary>Pops up when a tile with sizes is tapped. Result: the chosen MenuItemSize.</summary>
public sealed partial class SizePickerViewModel(MenuItem item, Core.Money.MoneyFormatter money) : DialogViewModel
{
    public string ItemName => item.Name;
    public IReadOnlyList<SizeChoice> Sizes { get; } =
        item.Sizes.Select(s => new SizeChoice(s, s.Name, money.Format(s.PriceMinor))).ToList();

    [RelayCommand]
    private void Pick(SizeChoice choice) => Close(choice.Size);

    public sealed record SizeChoice(MenuItemSize Size, string Name, string PriceText);
}
