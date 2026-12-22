using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;

namespace SnackPOS.App.ViewModels;

/// <summary>
/// The main window: which page is showing, the dialog on top (if any), the "saved" toast and the update banner.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly ShopContext _ctx;
    private readonly List<DialogViewModel> _dialogs = [];
    private readonly DispatcherTimer _toastTimer;
    private SellViewModel? _sell;

    public ShellViewModel(ShopContext ctx)
    {
        _ctx = ctx;
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            Toast = null;
        };
    }

    public ShopContext Context => _ctx;

    [ObservableProperty] private PageViewModel? _currentPage;
    [ObservableProperty] private DialogViewModel? _dialog;
    [ObservableProperty] private string? _toast;
    [ObservableProperty] private string? _updateVersion;

    public bool IsUpdateReady => UpdateVersion is not null;

    partial void OnUpdateVersionChanged(string? value) => OnPropertyChanged(nameof(IsUpdateReady));

    public SellViewModel Sell => _sell ??= new SellViewModel(_ctx, this);

    /// <summary>First screen: setup on the very first start, otherwise selling.</summary>
    public void Start()
    {
        if (string.IsNullOrWhiteSpace(_ctx.Settings.ShopName) || !_ctx.Settings.HasPin)
            Navigate(new FirstRunViewModel(_ctx, this));
        else
            GoToSell();
    }

    public void Navigate(PageViewModel page)
    {
        CurrentPage = page;
        page.OnShown();
    }

    [RelayCommand]
    public void GoToSell() => Navigate(Sell);

    /// <summary>"More" (top bar): asks for the PIN, then shows the admin menu.</summary>
    [RelayCommand]
    private async Task OpenMore()
    {
        if (await AskPin()) Navigate(new MoreViewModel(_ctx, this));
    }

    // ---------- Dialogs ----------

    public async Task<object?> ShowDialog(DialogViewModel dialog)
    {
        _dialogs.Add(dialog);
        dialog.Closed += OnDialogClosed;
        Dialog = dialog;
        return await dialog.Result;
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        if (sender is DialogViewModel d)
        {
            d.Closed -= OnDialogClosed;
            _dialogs.Remove(d);
        }
        Dialog = _dialogs.LastOrDefault();
    }

    /// <summary>Shows a plain message with an OK button (doesn't wait).</summary>
    public void ShowMessage(string message, string title = "") => _ = ShowDialog(new MessageDialogViewModel(message, title));

    public Task ShowMessageAsync(string message, string title = "") => ShowDialog(new MessageDialogViewModel(message, title));

    public async Task<bool> Confirm(string title, string message, string yes, string no = "Go back", bool danger = false) =>
        await ShowDialog(new ConfirmDialogViewModel(title, message, yes, no, danger)) is true;

    public async Task<string?> AskText(string title, string prompt, string initial = "", string ok = "OK", bool allowEmpty = false) =>
        await ShowDialog(new TextInputDialogViewModel(title, prompt, initial, ok, allowEmpty)) as string;

    public async Task<bool> AskPin() =>
        !_ctx.Settings.HasPin || await ShowDialog(new PinDialogViewModel(_ctx.Settings.VerifyPin)) is true;

    /// <summary>Escape key / "Back" on the top dialog.</summary>
    public void CancelTopDialog() => Dialog?.Cancel();

    // ---------- Toast ----------

    public void ShowToast(string text)
    {
        Toast = text;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // ---------- Updates ----------

    /// <summary>Quietly checks for an update in the background; shows the banner when one is downloaded.</summary>
    public async Task CheckForUpdatesAsync()
    {
        if (await _ctx.Updates.CheckAndDownloadAsync()) UpdateVersion = _ctx.Updates.ReadyVersion;
    }

    [RelayCommand]
    private async Task ApplyUpdate()
    {
        if (_sell is { HasOrder: true })
        {
            ShowMessage("There is an unfinished order on the selling screen. Please finish or clear it first.");
            return;
        }
        if (!await Confirm("Install the new version?",
                "SnackPOS will close for a moment and open again by itself. Your data is backed up first.",
                "Install and restart", "Later"))
            return;
        try
        {
            _ctx.Updates.ApplyAndRestart(() => _ctx.Backups.BackupNow("before-update"));
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Applying update failed", ex);
            ShowMessage("Couldn't install the update. SnackPOS will keep working on this version.");
        }
    }
}
