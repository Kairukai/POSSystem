using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;
using SnackPOS.Core.Settings;

namespace SnackPOS.App.ViewModels;

/// <summary>Very first start: shop name and admin PIN.</summary>
public sealed partial class FirstRunViewModel(ShopContext ctx, ShellViewModel shell) : PageViewModel(ctx, shell)
{
    public override string Title => "Welcome";

    [ObservableProperty] private string _shopName = ctx.Settings.ShopName;
    [ObservableProperty] private string _pin = "";
    [ObservableProperty] private string _pinAgain = "";
    [ObservableProperty] private string _error = "";

    public bool HasError => Error.Length > 0;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private void Start()
    {
        if (string.IsNullOrWhiteSpace(ShopName))
        {
            Error = "Enter the business name.";
            return;
        }
        if (!PinHasher.IsValidPin(Pin))
        {
            Error = "PIN must be 4–8 digits.";
            return;
        }
        if (Pin != PinAgain)
        {
            Error = "PINs do not match.";
            PinAgain = "";
            return;
        }
        if (!Try(() =>
            {
                Ctx.Settings.ShopName = ShopName;
                Ctx.Settings.SetPin(Pin);
            }, "save the settings"))
            return;

        Ctx.ReloadSettings();
        Ctx.Log.Info("First-run setup completed.");
        Shell.GoToSell();
    }
}
