using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SnackPOS.App.Infrastructure;

/// <summary>
/// A dialog shown inside the main window (over a dimmed background), never a separate OS window.
/// Await <see cref="Result"/> to get the answer.
/// </summary>
public abstract partial class DialogViewModel : ObservableObject
{
    private readonly TaskCompletionSource<object?> _done = new();

    public Task<object?> Result => _done.Task;

    /// <summary>Raised when the dialog closes; the shell uses it to hide the dialog.</summary>
    public event EventHandler? Closed;

    protected void Close(object? result)
    {
        if (_done.TrySetResult(result)) Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What closing by "Back"/Escape returns.</summary>
    [RelayCommand]
    public virtual void Cancel() => Close(null);
}

public sealed partial class MessageDialogViewModel(string message, string title = "", string okText = "OK") : DialogViewModel
{
    public string Title { get; } = title;
    public string Message { get; } = message;
    public string OkText { get; } = okText;
    public bool HasTitle => Title.Length > 0;

    [RelayCommand]
    private void Ok() => Close(true);
}

public sealed partial class ConfirmDialogViewModel(string title, string message, string yesText, string noText, bool danger)
    : DialogViewModel
{
    public string Title { get; } = title;
    public string Message { get; } = message;
    public string YesText { get; } = yesText;
    public string NoText { get; } = noText;
    public bool IsDanger { get; } = danger;
    public bool HasMessage => Message.Length > 0;

    [RelayCommand]
    private void Yes() => Close(true);

    [RelayCommand]
    private void No() => Close(false);
}

/// <summary>Asks for one line of text (a name, a reason).</summary>
public sealed partial class TextInputDialogViewModel(string title, string prompt, string initial, string okText, bool allowEmpty)
    : DialogViewModel
{
    public string Title { get; } = title;
    public string Prompt { get; } = prompt;
    public string OkText { get; } = okText;

    [ObservableProperty] private string _text = initial;

    [RelayCommand]
    private void Ok()
    {
        if (!allowEmpty && string.IsNullOrWhiteSpace(Text)) return;
        Close(Text.Trim());
    }
}
