using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;

namespace SnackPOS.App.ViewModels;

/// <summary>On-screen number pad for the admin PIN. Result: true when the right PIN was entered.</summary>
public sealed partial class PinDialogViewModel(Func<string, bool> verify) : DialogViewModel
{
    private const int MaxLength = 8;
    private string _pin = "";

    [ObservableProperty] private string _dots = "";
    [ObservableProperty] private string _error = "";

    public bool HasError => Error.Length > 0;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private void Digit(string d)
    {
        if (_pin.Length >= MaxLength) return;
        _pin += d;
        Error = "";
        Dots = new string('●', _pin.Length);
    }

    [RelayCommand]
    private void Backspace()
    {
        if (_pin.Length == 0) return;
        _pin = _pin[..^1];
        Dots = new string('●', _pin.Length);
    }

    [RelayCommand]
    private void Ok()
    {
        if (_pin.Length == 0) return;
        if (verify(_pin))
        {
            Close(true);
            return;
        }
        _pin = "";
        Dots = "";
        Error = "That PIN is not right. Please try again.";
    }

    /// <summary>Lets the physical keyboard type digits too.</summary>
    public void TypeKey(char c)
    {
        if (char.IsAsciiDigit(c)) Digit(c.ToString());
    }
}
