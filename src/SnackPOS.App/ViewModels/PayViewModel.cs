using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;
using SnackPOS.Core;
using SnackPOS.Core.Sales;

namespace SnackPOS.App.ViewModels;

/// <summary>
/// Pay dialog. Cash: bill buttons add up (₱100 + ₱100 + ₱20…), "Exact", or type the amount on the number pad;
/// the change is shown in giant text. GCash: exact amount, optional reference number.
/// Result: the saved <see cref="Sale"/>, or null if the cashier went back.
/// </summary>
public sealed partial class PayViewModel : DialogViewModel
{
    private readonly ShopContext _ctx;
    private readonly ShellViewModel _shell;
    private readonly Order _order;
    private string _typed = "";      // what was typed on the number pad
    private bool _typing;            // true while the amount comes from the number pad

    public PayViewModel(ShopContext ctx, ShellViewModel shell, Order order)
    {
        _ctx = ctx;
        _shell = shell;
        _order = order;
        var bills = ctx.Money.Currency.Code == "PHP" ? new long[] { 20, 50, 100, 200, 500, 1000 } : [1, 5, 10, 20, 50, 100];
        Bills = bills.Select(b => new BillButton(b * ctx.Money.Currency.MinorPerMajor, ctx.Money.FormatShort(b * ctx.Money.Currency.MinorPerMajor))).ToList();
    }

    public IReadOnlyList<BillButton> Bills { get; }

    public string TotalText => _ctx.Money.Format(_order.TotalMinor);
    public string ItemCountText => _order.ItemCount == 1 ? "1 item" : $"{_order.ItemCount} items";

    [ObservableProperty] private bool _isCash = true;
    [ObservableProperty] private long _tenderedMinor;
    [ObservableProperty] private string _reference = "";
    [ObservableProperty] private bool _isSaving;

    public bool IsGCash => !IsCash;
    public string TenderedText => _typing && _typed.Length > 0
        ? _ctx.Money.Currency.Symbol + _typed
        : _ctx.Money.Format(TenderedMinor);
    public bool HasTendered => TenderedMinor > 0;
    public bool IsEnough => TenderedMinor >= _order.TotalMinor;
    public string ChangeText => _ctx.Money.Format(Math.Max(0, TenderedMinor - _order.TotalMinor));
    public string StillNeededText => _ctx.Money.Format(Math.Max(0, _order.TotalMinor - TenderedMinor));
    public bool ShowChange => IsCash && HasTendered && IsEnough;
    public bool ShowStillNeeded => IsCash && HasTendered && !IsEnough;
    public bool CanFinish => !IsSaving && (IsGCash || IsEnough);

    partial void OnIsCashChanged(bool value) => RaiseAll();
    partial void OnTenderedMinorChanged(long value) => RaiseAll();
    partial void OnIsSavingChanged(bool value) => RaiseAll();

    private void RaiseAll()
    {
        foreach (var n in new[]
                 {
                     nameof(IsGCash), nameof(TenderedText), nameof(HasTendered), nameof(IsEnough), nameof(ChangeText),
                     nameof(StillNeededText), nameof(ShowChange), nameof(ShowStillNeeded), nameof(CanFinish),
                 })
            OnPropertyChanged(n);
        FinishCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void UseCash() => IsCash = true;

    [RelayCommand]
    private void UseGCash() => IsCash = false;

    [RelayCommand]
    private void AddBill(BillButton bill)
    {
        _typing = false;
        _typed = "";
        TenderedMinor += bill.AmountMinor;
    }

    [RelayCommand]
    private void Exact()
    {
        _typing = false;
        _typed = "";
        TenderedMinor = _order.TotalMinor;
    }

    [RelayCommand]
    private void ClearAmount()
    {
        _typing = false;
        _typed = "";
        TenderedMinor = 0;
    }

    [RelayCommand]
    private void Key(string key)
    {
        if (!_typing)
        {
            _typing = true;
            _typed = "";
        }
        var next = _typed;
        if (key == ".")
        {
            if (_ctx.Money.Currency.Decimals == 0 || next.Contains('.')) return;
            next = next.Length == 0 ? "0." : next + ".";
        }
        else
        {
            var dot = next.IndexOf('.');
            if (dot >= 0 && next.Length - dot - 1 >= _ctx.Money.Currency.Decimals) return;
            if (next == "0") next = "";
            next += key;
        }
        if (next.Replace(".", "").Length > 7) return;
        _typed = next;
        ApplyTyped();
    }

    [RelayCommand]
    private void Backspace()
    {
        if (!_typing || _typed.Length == 0)
        {
            ClearAmount();
            return;
        }
        _typed = _typed[..^1];
        ApplyTyped();
    }

    private void ApplyTyped()
    {
        var text = _typed.EndsWith('.') ? _typed[..^1] : _typed;
        TenderedMinor = _ctx.Money.TryParse(text, out var v) ? v : 0;
        OnPropertyChanged(nameof(TenderedText));
    }

    /// <summary>Lets the physical keyboard type the amount too.</summary>
    public void TypeKey(char c)
    {
        if (!IsCash) return;
        if (char.IsAsciiDigit(c)) Key(c.ToString(CultureInfo.InvariantCulture));
        else if (c == '.') Key(".");
    }

    [RelayCommand(CanExecute = nameof(CanFinish))]
    private void Finish()
    {
        IsSaving = true;
        try
        {
            var payment = IsCash ? Payment.Cash(TenderedMinor) : Payment.GCash(_order.TotalMinor, Reference);
            var sale = _ctx.Sales.CompleteSale(_order, payment);
            _ctx.Log.Info($"Sale {sale.Id}: {sale.TotalMinor} ({sale.PaymentMethod}).");
            Close(sale);
        }
        catch (UserFacingException ex)
        {
            _shell.ShowMessage(ex.Message);
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Saving sale failed", ex);
            _shell.ShowMessage("Couldn't save the sale. Please try again.");
        }
        finally
        {
            IsSaving = false;
        }
    }

    public sealed record BillButton(long AmountMinor, string Text);
}
