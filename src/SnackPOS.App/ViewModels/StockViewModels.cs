using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;
using SnackPOS.Core;
using SnackPOS.Core.Catalog;
using SnackPOS.Core.Inventory;

namespace SnackPOS.App.ViewModels;

// ============================== Stock list ==============================

public sealed partial class StockViewModel(ShopContext ctx, ShellViewModel shell) : PageViewModel(ctx, shell)
{
    public override string Title => "Stock";

    public ObservableCollection<StockRow> Rows { get; } = [];

    [ObservableProperty] private bool _onlyLow;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _summary = "";

    /// <summary>Prints the list as shown: the whole stock list, or a shopping list when "only low" is ticked.</summary>
    [RelayCommand]
    private void Print() => Shell.Navigate(new PrintPreviewViewModel(Ctx, Shell,
        Infrastructure.Printing.ReportDocuments.StockList(Ctx, OnlyLow), this));

    partial void OnOnlyLowChanged(bool value) => Load();

    public override void OnShown() => Load();

    private void Load()
    {
        Try(() =>
        {
            var all = Ctx.Inventory.GetStockLevels();
            var lowCount = all.Count(l => l.IsLow);
            Summary = all.Count == 0 ? "" : lowCount == 0 ? "Nothing is running low." :
                lowCount == 1 ? "1 item is running low." : $"{lowCount} items are running low.";
            Rows.Clear();
            foreach (var l in OnlyLow ? all.Where(l => l.IsLow) : all) Rows.Add(new StockRow(l));
            IsEmpty = all.Count == 0;
        }, "load the stock");
    }

    [RelayCommand]
    private void Add() => Shell.Navigate(new StockItemEditorViewModel(Ctx, Shell, null));

    [RelayCommand]
    private void Edit(StockRow row) => Shell.Navigate(new StockItemEditorViewModel(Ctx, Shell, Ctx.Catalog.GetStockItem(row.Level.StockItemId)));

    [RelayCommand]
    private Task Restock(StockRow row) => Change(row, StockChangeMode.Restock);

    [RelayCommand]
    private Task Count(StockRow row) => Change(row, StockChangeMode.Count);

    [RelayCommand]
    private Task UsedUp(StockRow row) => Change(row, StockChangeMode.UsedUp);

    private async Task Change(StockRow row, StockChangeMode mode)
    {
        if (await Shell.ShowDialog(new StockChangeViewModel(Ctx, row.Level, mode)) is true)
        {
            Shell.ShowToast("Stock updated.");
            Load();
        }
    }

    [RelayCommand]
    private async Task History(StockRow row) => await Shell.ShowDialog(new StockHistoryViewModel(Ctx, row.Level));
}

public sealed class StockRow(StockLevel level)
{
    public StockLevel Level { get; } = level;
    public string Name => Level.Name;
    public string QuantityText => Level.QuantityText;
    public bool IsLow => Level.IsLow;
    public bool IsNegative => Level.Quantity < 0;
    public string PackText => Level.PackSize is { } size && Level.Quantity > 0
        ? $"about {(Level.Quantity / (decimal)size).ToString("0.#", CultureInfo.InvariantCulture)} {Plural(Level.PackName ?? "pack", Level.Quantity != size)}"
        : "";
    public string LowText => IsNegative ? "Below zero – please count it" : IsLow ? "Running low" : "";
    public string Kind => Level.IsSoldAsIs ? "Menu item (sold as-is)" : "Ingredient";

    internal static string Plural(string word, bool many) =>
        !many || word.EndsWith('s') ? word : word.EndsWith('x') || word.EndsWith("ch", StringComparison.Ordinal) || word.EndsWith("sh", StringComparison.Ordinal) ? word + "es" : word + "s";
}

// ============================== Bought / Count / Used up ==============================

public enum StockChangeMode
{
    Restock,
    Count,
    UsedUp,
}

/// <summary>Dialog for one stock change. Result: true when saved.</summary>
public sealed partial class StockChangeViewModel : DialogViewModel
{
    private readonly ShopContext _ctx;
    private readonly StockLevel _level;

    public StockChangeViewModel(ShopContext ctx, StockLevel level, StockChangeMode mode)
    {
        _ctx = ctx;
        _level = level;
        Mode = mode;
        _inPacks = mode == StockChangeMode.Restock && level.PackSize is not null;
    }

    public StockChangeMode Mode { get; }
    public string ItemName => _level.Name;
    public string Title => Mode switch
    {
        StockChangeMode.Restock => $"Bought more {_level.Name}",
        StockChangeMode.Count => $"Count {_level.Name}",
        _ => $"{_level.Name} used up or thrown away",
    };
    public string Question => Mode switch
    {
        StockChangeMode.Restock => "How much did you buy?",
        StockChangeMode.Count => "How much is really there now?",
        _ => "How much?",
    };
    public string RecordedText => $"SnackPOS has {_level.QuantityText} recorded.";
    public bool IsUsedUp => Mode == StockChangeMode.UsedUp;
    public bool CanUsePacks => Mode == StockChangeMode.Restock && _level.PackSize is not null;
    public string PackChoiceText => $"In {StockRow.Plural(_level.PackName ?? "pack", true)} ({StockUnits.FormatQuantity(_level.PackSize ?? 0, _level.Unit)} each)";
    public string UnitChoiceText => $"In {_level.Unit.DisplayName()}";
    public string UnitText => InPacks ? StockRow.Plural(_level.PackName ?? "pack", true) : _level.Unit.DisplayName();
    public IReadOnlyList<string> Reasons { get; } = ["Spilled", "Expired", "Damaged", "Staff / own use", "Other"];

    [ObservableProperty] private bool _inPacks;
    [ObservableProperty] private string _amountText = "";
    [ObservableProperty] private string _reason = "";
    [ObservableProperty] private string _error = "";

    public bool InUnits => !InPacks;
    public bool HasError => Error.Length > 0;
    public string PreviewText => TryAmount(out var amount) && amount >= 0 ? Preview(amount) : "";

    partial void OnInPacksChanged(bool value)
    {
        OnPropertyChanged(nameof(InUnits));
        OnPropertyChanged(nameof(UnitText));
        OnPropertyChanged(nameof(PreviewText));
    }

    partial void OnAmountTextChanged(string value)
    {
        Error = "";
        OnPropertyChanged(nameof(PreviewText));
    }

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand] private void UsePacks() => InPacks = true;
    [RelayCommand] private void UseUnits() => InPacks = false;
    [RelayCommand] private void PickReason(string reason) => Reason = reason;

    private string Preview(long amount) => Mode switch
    {
        StockChangeMode.Restock => $"New amount: {StockUnits.FormatQuantity(_level.Quantity + amount, _level.Unit)}",
        StockChangeMode.Count => amount == _level.Quantity
            ? "That matches what SnackPOS has. 👍"
            : $"That is {StockUnits.FormatQuantity(Math.Abs(amount - _level.Quantity), _level.Unit)} {(amount > _level.Quantity ? "more" : "less")} than recorded.",
        _ => $"New amount: {StockUnits.FormatQuantity(_level.Quantity - amount, _level.Unit)}",
    };

    /// <summary>Amount in base units (g / ml / pcs). Packs may be fractional ("1.5 boxes").</summary>
    private bool TryAmount(out long amount)
    {
        amount = 0;
        var text = AmountText.Trim().Replace(",", "");
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)) return false;
        var baseUnits = InPacks ? value * (_level.PackSize ?? 1) : value;
        if (baseUnits != decimal.Truncate(baseUnits) || baseUnits > 100_000_000) return false;
        amount = (long)baseUnits;
        return true;
    }

    [RelayCommand]
    private void Save()
    {
        if (!TryAmount(out var amount))
        {
            Error = InPacks ? "Please type a number, like 2 or 1.5." : $"Please type a whole number of {_level.Unit.DisplayName()}.";
            return;
        }
        try
        {
            switch (Mode)
            {
                case StockChangeMode.Restock:
                    _ctx.Inventory.Restock(_level.StockItemId, amount);
                    break;
                case StockChangeMode.Count:
                    _ctx.Inventory.RecordCount(_level.StockItemId, amount);
                    break;
                default:
                    if (amount <= 0)
                    {
                        Error = "Please type how much.";
                        return;
                    }
                    _ctx.Inventory.Adjust(_level.StockItemId, -amount, Reason.Length > 0 ? Reason : null);
                    break;
            }
            Close(true);
        }
        catch (UserFacingException ex)
        {
            Error = ex.Message;
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Stock change failed", ex);
            Error = "Couldn't save. Please try again.";
        }
    }
}

// ============================== History ==============================

public sealed class StockHistoryViewModel : DialogViewModel
{
    public StockHistoryViewModel(ShopContext ctx, StockLevel level)
    {
        Title = $"{level.Name}: history";
        NowText = $"Now: {level.QuantityText}";
        try
        {
            Rows = ctx.Inventory.GetMovements(level.StockItemId, 300).Select(m => new HistoryRow(
                m.CreatedAt.ToString("ddd d MMM, h:mm tt", CultureInfo.InvariantCulture),
                m.Kind switch
                {
                    MovementKind.Sale => $"Sold (sale #{m.SaleId})",
                    MovementKind.Void => $"Cancelled sale #{m.SaleId}",
                    MovementKind.Restock => "Bought",
                    MovementKind.Count => "Counted",
                    _ => "Used up / thrown away",
                } + (string.IsNullOrEmpty(m.Note) ? "" : $" – {m.Note}"),
                (m.QuantityDelta > 0 ? "+" : "") + StockUnits.FormatQuantity(m.QuantityDelta, level.Unit),
                m.QuantityDelta < 0)).ToList();
        }
        catch (Exception ex)
        {
            ctx.Log.Error("Loading stock history failed", ex);
            Rows = [];
        }
    }

    public string Title { get; }
    public string NowText { get; }
    public IReadOnlyList<HistoryRow> Rows { get; }
    public bool IsEmpty => Rows.Count == 0;

    public sealed record HistoryRow(string When, string What, string Change, bool IsDecrease);
}

// ============================== Stock item editor ==============================

public sealed partial class StockItemEditorViewModel : PageViewModel
{
    private readonly StockItem? _existing;

    public StockItemEditorViewModel(ShopContext ctx, ShellViewModel shell, StockItem? existing) : base(ctx, shell)
    {
        _existing = existing;
        if (existing is null) return;
        _name = existing.Name;
        _unit = existing.Unit;
        _buyInPacks = existing.PackSize is not null;
        _packName = existing.PackName ?? "";
        _packSizeText = existing.PackSize?.ToString(CultureInfo.InvariantCulture) ?? "";
        _lowStockText = existing.LowStockLevel.ToString(CultureInfo.InvariantCulture);
    }

    public override string Title => _existing is null ? "New stock item" : $"Edit “{_existing.Name}”";
    public bool IsNew => _existing is null;
    public bool IsExisting => !IsNew;
    public bool IsSoldAsIs => _existing?.SoldAsIsMenuItemId is not null;
    public bool CanChooseUnit => !IsSoldAsIs;

    public IRelayCommand BackCommand => new RelayCommand(() => Shell.Navigate(new StockViewModel(Ctx, Shell)));

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private StockUnit _unit = StockUnit.Grams;
    [ObservableProperty] private bool _buyInPacks;
    [ObservableProperty] private string _packName = "";
    [ObservableProperty] private string _packSizeText = "";
    [ObservableProperty] private string _lowStockText = "";
    [ObservableProperty] private string _startingText = "";

    public bool IsPieces => Unit == StockUnit.Pieces;
    public bool IsGrams => Unit == StockUnit.Grams;
    public bool IsMl => Unit == StockUnit.Milliliters;
    public string UnitText => Unit.DisplayName();

    partial void OnUnitChanged(StockUnit value)
    {
        OnPropertyChanged(nameof(IsPieces));
        OnPropertyChanged(nameof(IsGrams));
        OnPropertyChanged(nameof(IsMl));
        OnPropertyChanged(nameof(UnitText));
    }

    [RelayCommand] private void Pieces() => Unit = StockUnit.Pieces;
    [RelayCommand] private void Grams() => Unit = StockUnit.Grams;
    [RelayCommand] private void Ml() => Unit = StockUnit.Milliliters;
    [RelayCommand] private void NoPacks() => BuyInPacks = false;
    [RelayCommand] private void Packs() => BuyInPacks = true;

    private static bool TryWhole(string text, out long value, bool allowEmpty)
    {
        value = 0;
        text = text.Trim().Replace(",", "");
        if (text.Length == 0) return allowEmpty;
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    [RelayCommand]
    private void Save()
    {
        long? packSize = null;
        if (BuyInPacks)
        {
            if (!TryWhole(PackSizeText, out var ps, allowEmpty: false) || ps <= 0)
            {
                Shell.ShowMessage($"How many {UnitText} are in one {(PackName.Trim().Length > 0 ? PackName.Trim() : "pack")}? Please type a whole number.");
                return;
            }
            packSize = ps;
        }
        if (!TryWhole(LowStockText, out var low, allowEmpty: true))
        {
            Shell.ShowMessage($"“Warn me when it gets below” must be a whole number of {UnitText}.");
            return;
        }
        if (!TryWhole(StartingText, out var starting, allowEmpty: true))
        {
            Shell.ShowMessage($"“How much do you have now?” must be a whole number of {UnitText}.");
            return;
        }

        var input = new StockItemInput(Name, Unit, low, BuyInPacks ? (PackName.Trim().Length > 0 ? PackName : "pack") : null, packSize);
        var ok = Try(() =>
        {
            if (_existing is null)
            {
                var id = Ctx.Catalog.AddStockItem(input);
                if (starting > 0) Ctx.Inventory.Restock(id, starting, "Starting stock");
            }
            else
            {
                Ctx.Catalog.UpdateStockItem(_existing.Id, input);
            }
        }, "save the stock item");
        if (!ok) return;
        Shell.ShowToast("Saved.");
        Shell.Navigate(new StockViewModel(Ctx, Shell));
    }

    [RelayCommand]
    private async Task Remove()
    {
        if (_existing is null) return;
        if (!await Shell.Confirm($"Remove “{_existing.Name}”?", "It will no longer be listed in Stock.", "Remove", danger: true))
            return;
        if (Try(() => Ctx.Catalog.ArchiveStockItem(_existing.Id), "remove the stock item"))
            Shell.Navigate(new StockViewModel(Ctx, Shell));
    }
}
