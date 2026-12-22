using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;
using SnackPOS.Core;
using SnackPOS.Core.Data;
using SnackPOS.Core.Money;
using SnackPOS.Core.Settings;

namespace SnackPOS.App.ViewModels;

public sealed partial class SettingsViewModel : PageViewModel
{
    public SettingsViewModel(ShopContext ctx, ShellViewModel shell) : base(ctx, shell)
    {
        _shopName = ctx.Settings.ShopName;
        _discountText = ctx.Settings.DiscountPercent.ToString(CultureInfo.InvariantCulture);
        _keepText = ctx.Settings.BackupKeepCount.ToString(CultureInfo.InvariantCulture);
        _selectedCurrency = ctx.Settings.Currency;
        Themes = ThemeManager.All.Select(t => new ThemeChoiceViewModel(t) { IsSelected = t.Key == ThemeManager.CurrentKey }).ToList();
    }

    // ---------- Look (theme) ----------

    public IReadOnlyList<ThemeChoiceViewModel> Themes { get; }

    [RelayCommand]
    private void ChooseTheme(ThemeChoiceViewModel choice)
    {
        ThemeManager.Apply(choice.Key);
        foreach (var t in Themes) t.IsSelected = t.Key == choice.Key;
        if (Try(() => Ctx.Settings.Set(ThemeManager.SettingKey, choice.Key), "save the look"))
            Shell.ShowToast($"Appearance set to “{choice.Name}”.");
    }

    public override string Title => "Settings";

    [ObservableProperty] private string _shopName;
    [ObservableProperty] private string _newPin = "";
    [ObservableProperty] private string _newPinAgain = "";
    [ObservableProperty] private string _discountText;
    [ObservableProperty] private string _keepText;
    [ObservableProperty] private CurrencyInfo _selectedCurrency;
    [ObservableProperty] private string _extraFolderText = "";
    [ObservableProperty] private bool _isCheckingUpdates;

    public IReadOnlyList<CurrencyInfo> Currencies => CurrencyInfo.Known;
    public ObservableCollection<BackupRow> Backups { get; } = [];
    public string VersionText => $"SnackPOS version {Core.AppInfo.Version}";
    public string DataFolder => Core.AppInfo.DataDirectory;
    public bool HasExtraFolder => Ctx.Settings.ExtraBackupFolder is not null;
    public bool CanCheckUpdates => Ctx.Updates.IsInstalled;

    public override void OnShown() => LoadBackups();

    private void LoadBackups()
    {
        Try(() =>
        {
            Backups.Clear();
            foreach (var b in Ctx.Backups.ListBackups().Take(15))
                Backups.Add(new BackupRow(b, b.CreatedAt.ToString("ddd d MMM yyyy, h:mm tt", CultureInfo.InvariantCulture), ReasonText(b.Reason)));
            ExtraFolderText = Ctx.Settings.ExtraBackupFolder is { } f
                ? $"Secondary copy: {f}"
                : "Backups are stored on this computer only. Set a USB drive or second folder for an extra copy.";
            OnPropertyChanged(nameof(HasExtraFolder));
        }, "load the backups");
    }

    private static string ReasonText(string reason) => reason switch
    {
        "daily" => "Daily",
        "closing" => "On exit",
        "manual" => "Manual",
        "before-update" => "Before an update",
        "before-restore" => "Before a restore",
        _ => reason,
    };

    [RelayCommand]
    private void SaveShopName()
    {
        if (string.IsNullOrWhiteSpace(ShopName))
        {
            Shell.ShowMessage("Enter the business name.");
            return;
        }
        if (Try(() => Ctx.Settings.ShopName = ShopName, "save the shop name"))
        {
            Ctx.ReloadSettings();
            Shell.ShowToast("Business name saved.");
        }
    }

    [RelayCommand]
    private void SavePin()
    {
        if (!PinHasher.IsValidPin(NewPin))
        {
            Shell.ShowMessage("PIN must be 4–8 digits.");
            return;
        }
        if (NewPin != NewPinAgain)
        {
            Shell.ShowMessage("PINs do not match.");
            NewPinAgain = "";
            return;
        }
        if (Try(() => Ctx.Settings.SetPin(NewPin), "change the PIN"))
        {
            NewPin = NewPinAgain = "";
            Shell.ShowToast("PIN changed.");
        }
    }

    [RelayCommand]
    private void SaveDiscount()
    {
        if (!int.TryParse(DiscountText.Trim().TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out var pct))
        {
            Shell.ShowMessage("Enter a whole number, e.g. 20.");
            return;
        }
        if (Try(() => Ctx.Settings.DiscountPercent = pct, "save the discount"))
            Shell.ShowToast($"Senior/PWD discount rate set to {pct}%.");
    }

    [RelayCommand]
    private async Task SaveCurrency()
    {
        if (SelectedCurrency == Ctx.Settings.Currency) return;
        if (!await Shell.Confirm($"Change the currency to {SelectedCurrency.DisplayName}?",
                "Prices are NOT converted: ₱45.00 would simply show as " + new MoneyFormatter(SelectedCurrency).Format(4500) +
                ". Change only during initial setup.", "Change currency"))
        {
            SelectedCurrency = Ctx.Settings.Currency;
            return;
        }
        if (Try(() => Ctx.Settings.Currency = SelectedCurrency, "change the currency"))
        {
            Ctx.ReloadSettings();
            Shell.ShowToast("Currency changed.");
        }
    }

    [RelayCommand]
    private void SaveKeep()
    {
        if (!int.TryParse(KeepText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var keep))
        {
            Shell.ShowMessage("Enter a whole number, e.g. 60.");
            return;
        }
        if (Try(() => Ctx.Settings.BackupKeepCount = keep, "save the setting")) Shell.ShowToast("Saved.");
    }

    [RelayCommand]
    private void BackupNow()
    {
        if (Try(() => Ctx.Backups.BackupNow("manual"), "make a backup"))
        {
            Shell.ShowToast("Backup made.");
            LoadBackups();
        }
    }

    [RelayCommand]
    private void ChooseExtraFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Secondary backup location" };
        if (dialog.ShowDialog() != true) return;
        if (Try(() =>
            {
                Ctx.Settings.ExtraBackupFolder = dialog.FolderName;
                Ctx.Backups.BackupNow("manual");
            }, "use that folder"))
        {
            Shell.ShowToast("Secondary backup location set.");
            LoadBackups();
        }
    }

    [RelayCommand]
    private void ClearExtraFolder()
    {
        if (Try(() => Ctx.Settings.ExtraBackupFolder = null, "save the setting")) LoadBackups();
    }

    [RelayCommand]
    private async Task Restore(BackupRow row)
    {
        if (!await Shell.Confirm($"Restore the backup from {row.WhenText}?",
                "Everything recorded after that time (sales, stock changes, menu changes) will be replaced by the backup. " +
                "The current data is backed up first.",
                "Restore backup", "Cancel", danger: true))
            return;
        if (!await Shell.AskPin()) return;
        if (!Try(() => Ctx.Backups.Restore(row.Info.FilePath), "restore the backup")) return;
        Ctx.Log.Info($"Restored backup {row.Info.FileName}");
        Ctx.ReloadSettings();
        Shell.Sell.ResetOrder();
        await Shell.ShowMessageAsync("The backup was restored.", "Done");
        Shell.Navigate(new SettingsViewModel(Ctx, Shell));
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataFolder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Ctx.Log.Error("Opening data folder failed", ex);
        }
    }

    [RelayCommand]
    private async Task CheckUpdates()
    {
        IsCheckingUpdates = true;
        try
        {
            await Shell.CheckForUpdatesAsync();
            Shell.ShowMessage(Shell.IsUpdateReady
                ? $"Version {Shell.UpdateVersion} is ready. Select “Install” at the top of the sales screen."
                : "No update available (or no internet connection).");
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }
}

public sealed record BackupRow(BackupInfo Info, string WhenText, string ReasonText)
{
    public string SizeText => Info.SizeBytes < 1024 * 1024
        ? $"{Info.SizeBytes / 1024.0:0} KB"
        : $"{Info.SizeBytes / 1024.0 / 1024.0:0.0} MB";
}

/// <summary>One theme card in Settings → Look, with a few preview colours.</summary>
public sealed partial class ThemeChoiceViewModel(ThemeInfo theme) : ObservableObject
{
    public string Key => theme.Key;
    public string Name => theme.Name;
    public string Description => theme.Description;
    public System.Windows.Media.Brush Ground => theme.Brush("Ground");
    public System.Windows.Media.Brush Panel => theme.Brush("Panel");
    public System.Windows.Media.Brush Line => theme.Brush("Line");
    public System.Windows.Media.Brush Text => theme.Brush("Text");
    public System.Windows.Media.Brush Muted => theme.Brush("Muted");
    public System.Windows.Media.Brush Accent => theme.Brush("Accent");
    public System.Windows.Media.Brush AccentDark => theme.Brush("AccentDark");
    public System.Windows.Media.Brush OnAccent => theme.Brush("OnAccent");
    public System.Windows.Media.Brush Tile1 => theme.Brush("Tile1");
    public System.Windows.Media.Brush Tile2 => theme.Brush("Tile2");
    public System.Windows.Media.Brush Tile3 => theme.Brush("Tile3");
    public System.Windows.Media.FontFamily Font => theme.Resources["UiFont"] as System.Windows.Media.FontFamily
                                                    ?? new System.Windows.Media.FontFamily("Segoe UI");
    [ObservableProperty] private bool _isSelected;
}
