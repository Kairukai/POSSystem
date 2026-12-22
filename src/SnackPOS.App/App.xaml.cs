using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using SnackPOS.App.Infrastructure;
using SnackPOS.App.Services;
using SnackPOS.App.ViewModels;
using SnackPOS.Core;
using SnackPOS.Core.Catalog;
using SnackPOS.Core.Data;
using SnackPOS.Core.Inventory;
using SnackPOS.Core.Logging;
using SnackPOS.Core.Reports;
using SnackPOS.Core.Sales;
using SnackPOS.Core.Settings;

namespace SnackPOS.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private ServiceProvider? _services;
    private FileLog? _log;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Only one SnackPOS at a time: two windows selling at once would only confuse.
        _singleInstance = new Mutex(true, @"Local\SnackPOS-SingleInstance", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("SnackPOS is already open. Look for it on the taskbar at the bottom of the screen.", "SnackPOS",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        Directory.CreateDirectory(AppInfo.DataDirectory);
        _log = new FileLog(AppInfo.LogDirectory);
        _log.Info($"Starting SnackPOS {AppInfo.Version}. Data: {AppInfo.DataDirectory}");
        HookUnhandledErrors(_log);
        BindingErrorLog.Attach(_log);

        var clock = TimeProvider.System;
        var db = new Database(AppInfo.DatabasePath);
        var settings = new SettingsService(db);
        var backups = new BackupService(db, AppInfo.BackupDirectory, clock,
            keepCount: () => SafeSetting(() => settings.BackupKeepCount, SettingsService.DefaultBackupKeepCount),
            extraFolder: () => SafeSetting(() => settings.ExtraBackupFolder, null),
            log: _log);

        try
        {
            DataStartup.Run(db, backups, _log);
        }
        catch (Exception ex)
        {
            _log.Error("Startup failed: could not open or update the database", ex);
            MessageBox.Show(
                "SnackPOS couldn't open its data, so it can't start.\n\nNothing has been deleted. Please call for help " +
                "and mention this message.\n\nDetails were saved in the Logs folder.", "SnackPOS", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        // The chosen look; a missing or broken setting just means the default theme.
        try { ThemeManager.Apply(SafeSetting(() => settings.Get(ThemeManager.SettingKey), null)); }
        catch (Exception ex) { _log.Error("Could not apply the theme; using the default look", ex); }

        var services = new ServiceCollection();
        services.AddSingleton(_log);
        services.AddSingleton(clock);
        services.AddSingleton(db);
        services.AddSingleton(settings);
        services.AddSingleton(backups);
        services.AddSingleton<CatalogService>();
        services.AddSingleton<InventoryService>();
        services.AddSingleton<SalesService>();
        services.AddSingleton<ReportService>();
        services.AddSingleton<ExpenseService>();
        services.AddSingleton<UpdateService>();
        services.AddSingleton<ShopContext>();
        services.AddSingleton<ShellViewModel>();
        _services = services.BuildServiceProvider();

        var shell = _services.GetRequiredService<ShellViewModel>();
        shell.Start();
        var window = new MainWindow(shell);
        MainWindow = window;
        window.Show();

        // Quietly look for an update once the window is up; never blocks or bothers anyone.
        Dispatcher.InvokeAsync(() => _ = shell.CheckForUpdatesAsync(), DispatcherPriority.ApplicationIdle);

        // The app may stay open for days: keep making the daily backup, and look for updates now and then.
        _housekeeping = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _housekeeping.Tick += (_, _) => Housekeeping(backups, shell);
        _housekeeping.Start();
    }

    private DispatcherTimer? _housekeeping;
    private int _housekeepingTicks;

    private void Housekeeping(BackupService backups, ShellViewModel shell)
    {
        try
        {
            backups.EnsureDailyBackup();
        }
        catch (Exception ex)
        {
            _log?.Error("Daily backup failed", ex);
        }
        if (++_housekeepingTicks % 6 == 0 && !shell.IsUpdateReady) _ = shell.CheckForUpdatesAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _housekeeping?.Stop();
        try
        {
            _services?.GetService<BackupService>()?.BackupOnClose();
            _log?.Info("SnackPOS closed.");
        }
        catch (Exception ex)
        {
            _log?.Error("Closing backup failed", ex);
        }
        _services?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private static T SafeSetting<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch
        {
            return fallback; // e.g. before the settings table exists
        }
    }

    /// <summary>Last line of defence: log the details, show a calm message, keep the app running.</summary>
    private void HookUnhandledErrors(FileLog log)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            log.Error("Unhandled UI error", args.Exception);
            args.Handled = true;
            var shell = _services?.GetService<ShellViewModel>();
            if (shell is not null) shell.ShowMessage("Something went wrong. Please try again.");
            else MessageBox.Show("Something went wrong. Please try again.", "SnackPOS");
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            log.Error("Unobserved task error", args.Exception);
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            log.Error("Fatal error", args.ExceptionObject as Exception);
    }
}
