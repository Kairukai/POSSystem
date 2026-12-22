using System.Globalization;
using System.Text;

namespace SnackPOS.Core.Logging;

/// <summary>
/// Technical log for the developer: one text file per day in the logs folder, the last 30 days kept.
/// Not shown in the UI; the user sees plain-language messages instead.
/// </summary>
public sealed class FileLog
{
    private readonly string _directory;
    private readonly TimeProvider _clock;
    private readonly object _lock = new();

    public FileLog(string directory, TimeProvider? clock = null, int keepDays = 30)
    {
        _directory = directory;
        _clock = clock ?? TimeProvider.System;
        try
        {
            Directory.CreateDirectory(directory);
            var cutoff = _clock.GetLocalNow().DateTime.Date.AddDays(-keepDays);
            foreach (var file in Directory.EnumerateFiles(directory, "snackpos-*.log"))
            {
                if (File.GetLastWriteTime(file) < cutoff) File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never crash the app.
        }
    }

    public void Info(string message) => Write("INFO ", message, null);

    public void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private void Write(string level, string message, Exception? ex)
    {
        var now = _clock.GetLocalNow();
        var sb = new StringBuilder()
            .Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
            .Append(' ').Append(level).Append(' ').Append(message).AppendLine();
        if (ex is not null) sb.AppendLine(ex.ToString());
        var path = Path.Combine(_directory, $"snackpos-{now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");
        try
        {
            lock (_lock) File.AppendAllText(path, sb.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
