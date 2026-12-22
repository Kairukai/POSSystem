using System.Diagnostics;
using SnackPOS.Core.Logging;

namespace SnackPOS.App.Infrastructure;

/// <summary>
/// Debug builds only: writes WPF data-binding errors (a misspelt property name, a wrong type) to the log.
/// WPF normally reports these only to an attached debugger, so they would otherwise go unnoticed.
/// </summary>
public sealed class BindingErrorLog(FileLog log) : TraceListener
{
    private readonly System.Text.StringBuilder _line = new();

    [Conditional("DEBUG")]
    public static void Attach(FileLog log)
    {
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(new BindingErrorLog(log));
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
    }

    public override void Write(string? message) => _line.Append(message);

    public override void WriteLine(string? message)
    {
        _line.Append(message);
        log.Info("BINDING " + _line);
        _line.Clear();
    }
}
