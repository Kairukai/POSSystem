using System.IO;
using SnackPOS.Core.Logging;
using Velopack;
using Velopack.Sources;

namespace SnackPOS.App.Services;

/// <summary>
/// In-app updates via Velopack, from the GitHub Releases of the (public) repo.
/// Offline-first: every failure is logged and ignored, the shop keeps working.
/// Flow: check quietly at startup → download in the background → banner "A new version is ready" →
/// user confirms → back up the database → apply and restart.
/// </summary>
public sealed class UpdateService(FileLog log)
{
    public const string RepoUrl = "https://github.com/Kairukai/POSSystem";

    /// <summary>
    /// Testing aid: set this environment variable to a folder (or http URL) holding Velopack release files to
    /// update from there instead of GitHub.
    /// </summary>
    public const string SourceOverrideVariable = "SNACKPOS_UPDATE_SOURCE";

    private readonly UpdateManager _manager = new(CreateSource());

    private static IUpdateSource CreateSource()
    {
        var custom = Environment.GetEnvironmentVariable(SourceOverrideVariable);
        if (string.IsNullOrWhiteSpace(custom)) return new GithubSource(RepoUrl, accessToken: null, prerelease: false);
        return custom.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? new SimpleWebSource(custom)
            : new SimpleFileSource(new DirectoryInfo(custom));
    }
    private UpdateInfo? _ready;

    /// <summary>False when running from Visual Studio / dotnet run: updates only work in the installed app.</summary>
    public bool IsInstalled => _manager.IsInstalled;

    /// <summary>The downloaded version waiting to be applied, e.g. "0.3.0".</summary>
    public string? ReadyVersion => _ready?.TargetFullRelease.Version.ToString();

    /// <summary>Checks for a newer version and downloads it. Returns true when one is ready to apply.</summary>
    public async Task<bool> CheckAndDownloadAsync(CancellationToken cancel = default)
    {
        if (!IsInstalled) return false;
        try
        {
            var info = await _manager.CheckForUpdatesAsync().WaitAsync(cancel);
            if (info is null) return false;
            log.Info($"Update found: {info.TargetFullRelease.Version}. Downloading.");
            await _manager.DownloadUpdatesAsync(info, cancelToken: cancel);
            _ready = info;
            log.Info("Update downloaded and ready.");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // No internet, GitHub down, repo still private… none of it matters to the shop.
            log.Info($"Update check skipped: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Backs up the data, then closes the app, installs the update and starts the new version.
    /// Only call between sales (the UI never offers it while an order is open).
    /// </summary>
    public void ApplyAndRestart(Action backupFirst)
    {
        if (_ready is null) return;
        backupFirst();
        log.Info($"Applying update {ReadyVersion} and restarting.");
        _manager.ApplyUpdatesAndRestart(_ready);
    }
}
