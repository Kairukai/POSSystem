using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;
using SnackPOS.Core.Catalog;
using SnackPOS.Core.Inventory;

namespace SnackPOS.App.ViewModels;

// ============================== Menu list ==============================

public sealed partial class MenuAdminViewModel(ShopContext ctx, ShellViewModel shell) : PageViewModel(ctx, shell)
{
    public override string Title => "Menu";

    public ObservableCollection<MenuGroup> Groups { get; } = [];

    [ObservableProperty] private bool _showRemoved;
    [ObservableProperty] private bool _isEmpty;

    partial void OnShowRemovedChanged(bool value) => Load();

    public override void OnShown() => Load();

    private void Load()
    {
        Try(() =>
        {
            var categories = Ctx.Catalog.GetCategories();
            var stock = Ctx.Catalog.GetStockItems(includeArchived: true).ToDictionary(s => s.Id);
            var items = Ctx.Catalog.GetMenuItems(includeArchived: ShowRemoved);
            Groups.Clear();
            foreach (var c in categories)
                AddGroup(c.Name, items.Where(i => i.CategoryId == c.Id), stock);
            AddGroup(categories.Count == 0 ? "All items" : "No category",
                items.Where(i => i.CategoryId is null || categories.All(c => c.Id != i.CategoryId)), stock);
            IsEmpty = items.Count == 0;
        }, "load the menu");
    }

    private void AddGroup(string name, IEnumerable<MenuItem> items, Dictionary<long, StockItem> stock)
    {
        var rows = items.Select(i => new MenuRow(i, Describe(i, stock), Prices(i))).ToList();
        if (rows.Count > 0) Groups.Add(new MenuGroup(name, rows));
    }

    private string Prices(MenuItem i) => i.HasSizes
        ? string.Join("  ·  ", i.Sizes.Select(s => $"{s.Name} {Ctx.Money.Format(s.PriceMinor)}"))
        : i.Sizes.Count > 0 ? Ctx.Money.Format(i.Sizes[0].PriceMinor) : "";

    private static string Describe(MenuItem i, Dictionary<long, StockItem> stock)
    {
        if (i.IsSoldAsIs) return "Sold as-is";
        var ingredients = i.Sizes.SelectMany(s => s.Recipe).Select(r => r.StockItemId).Distinct()
            .Select(id => stock.TryGetValue(id, out var s) ? s.Name : "?").ToList();
        return ingredients.Count == 0 ? "No ingredients (stock not tracked)" : "Uses " + string.Join(", ", ingredients);
    }

    [RelayCommand]
    private void Add() => Shell.Navigate(new MenuItemEditorViewModel(Ctx, Shell, null));

    [RelayCommand]
    private void Edit(MenuRow row)
    {
        if (row.IsRemoved) return;
        Shell.Navigate(new MenuItemEditorViewModel(Ctx, Shell, row.Item));
    }

    [RelayCommand]
    private void Restore(MenuRow row)
    {
        if (Try(() => Ctx.Catalog.RestoreMenuItem(row.Item.Id), "put the item back")) Load();
    }

    [RelayCommand]
    private void MoveUp(MenuRow row) => Move(row, -1);

    [RelayCommand]
    private void MoveDown(MenuRow row) => Move(row, +1);

    private void Move(MenuRow row, int delta)
    {
        var group = Groups.FirstOrDefault(g => g.Items.Contains(row));
        if (group is null) return;
        var ids = group.Items.Where(r => !r.IsRemoved).Select(r => r.Item.Id).ToList();
        var i = ids.IndexOf(row.Item.Id);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= ids.Count) return;
        (ids[i], ids[j]) = (ids[j], ids[i]);
        if (Try(() => Ctx.Catalog.SetMenuItemOrder(ids), "change the order")) Load();
    }

    [RelayCommand]
    private void OpenCategories() => Shell.Navigate(new CategoriesViewModel(Ctx, Shell));
}

public sealed record MenuGroup(string Name, IReadOnlyList<MenuRow> Items);

public sealed record MenuRow(MenuItem Item, string Description, string PricesText)
{
    public string Name => Item.Name;
    public bool IsRemoved => !Item.IsActive;
    public bool IsActive => Item.IsActive;
}

// ============================== Categories ==============================

public sealed partial class CategoriesViewModel(ShopContext ctx, ShellViewModel shell) : PageViewModel(ctx, shell)
{
    public override string Title => "Categories";

    public ObservableCollection<Category> Categories { get; } = [];

    public IRelayCommand BackCommand => new RelayCommand(() => Shell.Navigate(new MenuAdminViewModel(Ctx, Shell)));

    public override void OnShown() => Load();

    private void Load()
    {
        Categories.Clear();
        Try(() =>
        {
            foreach (var c in Ctx.Catalog.GetCategories()) Categories.Add(c);
        }, "load the categories");
    }

    [RelayCommand]
    private async Task Add()
    {
        var name = await Shell.AskText("New category", "Name (for example Drinks, Snacks)", ok: "Add");
        if (name is null) return;
        if (Try(() => Ctx.Catalog.AddCategory(name), "add the category")) Load();
    }

    [RelayCommand]
    private async Task Rename(Category c)
    {
        var name = await Shell.AskText("Rename category", "New name", c.Name, ok: "Save");
        if (name is null) return;
        if (Try(() => Ctx.Catalog.RenameCategory(c.Id, name), "rename the category")) Load();
    }

    [RelayCommand]
    private async Task Remove(Category c)
    {
        if (!await Shell.Confirm($"Remove “{c.Name}”?", "The category tab will disappear from the sell screen.", "Remove", danger: true))
            return;
        if (Try(() => Ctx.Catalog.ArchiveCategory(c.Id), "remove the category")) Load();
    }

    [RelayCommand]
    private void MoveUp(Category c) => Move(c, -1);

    [RelayCommand]
    private void MoveDown(Category c) => Move(c, +1);

    private void Move(Category c, int delta)
    {
        var ids = Categories.Select(x => x.Id).ToList();
        var i = ids.IndexOf(c.Id);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= ids.Count) return;
        (ids[i], ids[j]) = (ids[j], ids[i]);
        if (Try(() => Ctx.Catalog.SetCategoryOrder(ids), "change the order")) Load();
    }
}

// ============================== Menu item editor ==============================

public sealed record CategoryOption(long? Id, string Name);

public sealed partial class MenuItemEditorViewModel : PageViewModel
{
    private readonly MenuItem? _existing;

    public MenuItemEditorViewModel(ShopContext ctx, ShellViewModel shell, MenuItem? existing) : base(ctx, shell)
    {
        _existing = existing;
        CategoryOptions = [new CategoryOption(null, "(no category)"), .. ctx.Catalog.GetCategories().Select(c => new CategoryOption(c.Id, c.Name))];
        LoadStockOptions();

        if (existing is null)
        {
            _selectedCategory = CategoryOptions[0];
            _isAsIs = true;
            Sizes.Add(NewSize());
            return;
        }

        _name = existing.Name;
        _selectedCategory = CategoryOptions.FirstOrDefault(c => c.Id == existing.CategoryId) ?? CategoryOptions[0];
        _isAsIs = existing.IsSoldAsIs;
        _hasSizes = existing.HasSizes;
        _photo = Photos.For(existing, ctx.Catalog);
        foreach (var s in existing.Sizes)
        {
            var size = NewSize();
            size.Id = s.Id;
            size.Name = s.Name;
            size.PriceText = ctx.Money.FormatPlain(s.PriceMinor);
            foreach (var r in s.Recipe)
            {
                var ing = size.AddIngredientRow();
                ing.Stock = StockOptions.FirstOrDefault(o => o.Id == r.StockItemId);
                ing.AmountText = r.Quantity.ToString(CultureInfo.InvariantCulture);
            }
            Sizes.Add(size);
        }
        if (existing.SoldAsIsStockItemId is { } stockId)
        {
            var stock = ctx.Catalog.GetStockItem(stockId);
            _lowStockText = stock.LowStockLevel.ToString(CultureInfo.InvariantCulture);
        }
        if (Sizes.Count == 0) Sizes.Add(NewSize());
    }

    public override string Title => IsNew ? "New menu item" : $"Edit “{_existing!.Name}”";

    public bool IsNew => _existing is null;
    public bool IsExisting => !IsNew;
    public IReadOnlyList<CategoryOption> CategoryOptions { get; }
    public ObservableCollection<StockItem> StockOptions { get; } = [];
    public ObservableCollection<SizeEditorViewModel> Sizes { get; } = [];
    public string CurrencySymbol => Ctx.Money.Currency.Symbol;

    public IRelayCommand BackCommand => new RelayCommand(() => Shell.Navigate(new MenuAdminViewModel(Ctx, Shell)));

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private CategoryOption _selectedCategory;
    [ObservableProperty] private bool _isAsIs;
    [ObservableProperty] private bool _hasSizes;
    [ObservableProperty] private string _lowStockText = "5";
    [ObservableProperty] private string _startingStockText = "";

    /// <summary>The photo shown in the editor (saved, or newly chosen but not yet saved).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPhoto), nameof(PhotoButtonText), nameof(PhotoBrush))]
    private System.Windows.Media.ImageSource? _photo;
    public bool HasPhoto => Photo is not null;
    public System.Windows.Media.Brush? PhotoBrush => Photos.ToBrush(Photo);
    public string PhotoButtonText => HasPhoto ? "Change photo" : "Choose photo";
    private byte[]? _newPhoto;      // chosen, saved with the item
    private bool _photoRemoved;     // "Remove photo" tapped, applied on save

    [RelayCommand]
    private void ChoosePhoto()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a photo",
            Filter = Photos.FileFilter,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var bytes = Photos.PrepareFromFile(dialog.FileName);
            Photo = Photos.ToImage(bytes) ?? throw new NotSupportedException("Prepared photo could not be decoded.");
            _newPhoto = bytes;
            _photoRemoved = false;
        }
        catch (Exception ex)
        {
            Ctx.Log.Error($"Could not read picture {dialog.FileName}", ex);
            Shell.ShowMessage("Couldn't open that picture. Please choose a photo (for example a JPG or PNG file).");
        }
    }

    [RelayCommand]
    private void RemovePhoto()
    {
        Photo = null;
        _newPhoto = null;
        _photoRemoved = true;
    }

    private void SavePhoto(long menuItemId)
    {
        if (_newPhoto is not null) Ctx.Catalog.SetMenuItemPhoto(menuItemId, _newPhoto);
        else if (_photoRemoved) Ctx.Catalog.RemoveMenuItemPhoto(menuItemId);
    }

    public bool IsMadeFromIngredients => !IsAsIs;
    public bool HasNoStockItems => StockOptions.Count == 0;
    public SizeEditorViewModel FirstSize => Sizes[0];

    partial void OnIsAsIsChanged(bool value)
    {
        OnPropertyChanged(nameof(IsMadeFromIngredients));
        if (value) HasSizes = false;
        // Show one empty ingredient row so the next step is obvious.
        else if (Sizes.All(s => s.Ingredients.Count == 0)) Sizes[0].AddIngredientRow();
    }

    partial void OnHasSizesChanged(bool value)
    {
        if (value && Sizes.Count == 1)
        {
            Sizes.Add(NewSize(copyFrom: Sizes[0]));
        }
        else if (!value)
        {
            while (Sizes.Count > 1) Sizes.RemoveAt(Sizes.Count - 1);
            Sizes[0].Name = "";
        }
        foreach (var s in Sizes) s.ShowName = value;
    }

    private SizeEditorViewModel NewSize(SizeEditorViewModel? copyFrom = null)
    {
        var size = new SizeEditorViewModel(this) { ShowName = HasSizes };
        if (copyFrom is not null)
        {
            foreach (var ing in copyFrom.Ingredients)
            {
                var row = size.AddIngredientRow();
                row.Stock = ing.Stock;
                row.AmountText = ing.AmountText;
            }
        }
        return size;
    }

    private void LoadStockOptions()
    {
        StockOptions.Clear();
        foreach (var s in Ctx.Catalog.GetStockItems().Where(s => s.SoldAsIsMenuItemId is null)) StockOptions.Add(s);
        OnPropertyChanged(nameof(HasNoStockItems));
    }

    [RelayCommand] private void ChooseAsIs() => IsAsIs = true;
    [RelayCommand] private void ChooseIngredients() => IsAsIs = false;
    [RelayCommand] private void UseSizes() => HasSizes = true;
    [RelayCommand] private void UseOnePrice() => HasSizes = false;

    [RelayCommand]
    private void AddSize() => Sizes.Add(NewSize(copyFrom: Sizes.LastOrDefault()));

    [RelayCommand]
    private void RemoveSize(SizeEditorViewModel size)
    {
        if (Sizes.Count <= 1) return;
        Sizes.Remove(size);
        if (Sizes.Count == 1) HasSizes = false; // one size left = a single-price item
    }

    /// <summary>Adds a stock item without leaving this screen.</summary>
    [RelayCommand]
    private async Task NewStockItem()
    {
        var editor = new QuickStockItemViewModel(Ctx);
        if (await Shell.ShowDialog(editor) is not long id) return;
        LoadStockOptions();
        // Fill the first empty ingredient row with it, as a convenience.
        var empty = Sizes.SelectMany(s => s.Ingredients).FirstOrDefault(i => i.Stock is null);
        if (empty is not null) empty.Stock = StockOptions.FirstOrDefault(s => s.Id == id);
    }

    [RelayCommand]
    private void Save()
    {
        if (!TryBuildInput(out var input, out var error))
        {
            Shell.ShowMessage(error);
            return;
        }
        long startingStock = 0;
        if (IsNew && IsAsIs && StartingStockText.Trim().Length > 0 &&
            (!long.TryParse(StartingStockText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out startingStock)))
        {
            Shell.ShowMessage("“How many do you have now?” must be a whole number.");
            return;
        }

        var ok = Try(() =>
        {
            if (IsNew)
            {
                var id = Ctx.Catalog.AddMenuItem(input);
                SavePhoto(id);
                if (IsAsIs && startingStock > 0)
                {
                    var stockId = Ctx.Catalog.GetMenuItem(id).SoldAsIsStockItemId!.Value;
                    Ctx.Inventory.Restock(stockId, startingStock, "Starting stock");
                }
            }
            else
            {
                Ctx.Catalog.UpdateMenuItem(_existing!.Id, input);
                SavePhoto(_existing.Id);
            }
        }, "save the item");
        if (!ok) return;
        Shell.ShowToast(IsNew ? $"“{input.Name.Trim()}” added to the menu." : "Saved.");
        Shell.Navigate(new MenuAdminViewModel(Ctx, Shell));
    }

    private bool TryBuildInput(out MenuItemInput input, out string error)
    {
        input = null!;
        error = "";
        var sizes = new List<SizeInput>();
        foreach (var s in Sizes)
        {
            var label = HasSizes && s.Name.Trim().Length > 0 ? $" for {s.Name.Trim()}" : "";
            if (!Ctx.Money.TryParse(s.PriceText, out var price))
            {
                error = $"Please type a price{label} (for example 45 or 45.50).";
                return false;
            }
            var recipe = new List<RecipeLine>();
            if (!IsAsIs)
            {
                foreach (var ing in s.Ingredients)
                {
                    if (ing.Stock is null && ing.AmountText.Trim().Length == 0) continue; // empty row
                    if (ing.Stock is null)
                    {
                        error = $"Please pick the ingredient{label}, or remove the empty row.";
                        return false;
                    }
                    if (!long.TryParse(ing.AmountText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var qty) || qty <= 0)
                    {
                        error = $"How much {ing.Stock.Name}{label}? Please type a whole number of {ing.Stock.Unit.DisplayName()}.";
                        return false;
                    }
                    recipe.Add(new RecipeLine(ing.Stock.Id, qty));
                }
            }
            sizes.Add(new SizeInput(HasSizes ? s.Name : "", price, recipe, s.Id));
        }

        long low = 0;
        if (IsAsIs && LowStockText.Trim().Length > 0 &&
            !long.TryParse(LowStockText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out low))
        {
            error = "“Warn me when there are only … left” must be a whole number.";
            return false;
        }
        input = new MenuItemInput(Name, SelectedCategory.Id, sizes, IsAsIs, low);
        return true;
    }

    [RelayCommand]
    private async Task RemoveFromMenu()
    {
        if (_existing is null) return;
        if (!await Shell.Confirm($"Remove “{_existing.Name}” from the menu?",
                "Its past sales stay in the reports. You can put it back later (Menu → Show removed items).",
                "Remove from menu", danger: true))
            return;
        if (Try(() => Ctx.Catalog.ArchiveMenuItem(_existing.Id), "remove the item"))
        {
            Shell.ShowToast("Removed from the menu.");
            Shell.Navigate(new MenuAdminViewModel(Ctx, Shell));
        }
    }
}

public sealed partial class SizeEditorViewModel(MenuItemEditorViewModel owner) : ObservableObject
{
    public MenuItemEditorViewModel Owner { get; } = owner;
    public long? Id { get; set; }

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _priceText = "";
    [ObservableProperty] private bool _showName;

    public ObservableCollection<IngredientEditorViewModel> Ingredients { get; } = [];

    public IngredientEditorViewModel AddIngredientRow()
    {
        var row = new IngredientEditorViewModel(this);
        Ingredients.Add(row);
        return row;
    }

    [RelayCommand]
    private void AddIngredient() => AddIngredientRow();

    [RelayCommand]
    private void RemoveIngredient(IngredientEditorViewModel row) => Ingredients.Remove(row);
}

public sealed partial class IngredientEditorViewModel(SizeEditorViewModel size) : ObservableObject
{
    public SizeEditorViewModel Size { get; } = size;
    public ObservableCollection<StockItem> StockOptions => Size.Owner.StockOptions;

    [ObservableProperty] private StockItem? _stock;
    [ObservableProperty] private string _amountText = "";

    public string UnitText => Stock?.Unit.DisplayName() ?? "";

    partial void OnStockChanged(StockItem? value) => OnPropertyChanged(nameof(UnitText));
}

/// <summary>Small dialog to add a stock item from the menu editor. Result: the new stock item's id.</summary>
public sealed partial class QuickStockItemViewModel(ShopContext ctx) : DialogViewModel
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private StockUnit _unit = StockUnit.Grams;
    [ObservableProperty] private string _error = "";

    public bool IsPieces => Unit == StockUnit.Pieces;
    public bool IsGrams => Unit == StockUnit.Grams;
    public bool IsMl => Unit == StockUnit.Milliliters;
    public bool HasError => Error.Length > 0;

    partial void OnUnitChanged(StockUnit value)
    {
        OnPropertyChanged(nameof(IsPieces));
        OnPropertyChanged(nameof(IsGrams));
        OnPropertyChanged(nameof(IsMl));
    }

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand] private void Pieces() => Unit = StockUnit.Pieces;
    [RelayCommand] private void Grams() => Unit = StockUnit.Grams;
    [RelayCommand] private void Ml() => Unit = StockUnit.Milliliters;

    [RelayCommand]
    private void Ok()
    {
        try
        {
            Close(ctx.Catalog.AddStockItem(new StockItemInput(Name, Unit)));
        }
        catch (Core.UserFacingException ex)
        {
            Error = ex.Message;
        }
        catch (Exception ex)
        {
            ctx.Log.Error("Quick-add stock item failed", ex);
            Error = "Couldn't save. Please try again.";
        }
    }
}
