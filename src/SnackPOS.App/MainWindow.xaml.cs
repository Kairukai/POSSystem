using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SnackPOS.App.ViewModels;

namespace SnackPOS.App;

public partial class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private bool _closeConfirmed;

    public MainWindow(ShellViewModel shell)
    {
        InitializeComponent();
        _shell = shell;
        DataContext = shell;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewTextInput += OnPreviewTextInput;
    }

    // ---------- Scaling ----------
    // The UI is designed for a 1600×900 window. Smaller or bigger windows scale the whole UI evenly, and the layout
    // still fills the window (LayoutTransform measures the content at size / scale).
    private const double DesignWidth = 1600, DesignHeight = 900, MinScale = 0.7, MaxScale = 1.6;

    private void ScaleHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var w = ScaleHost.ActualWidth;
        var h = ScaleHost.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var scale = Math.Clamp(Math.Min(w / DesignWidth, h / DesignHeight), MinScale, MaxScale);
        UiScale.ScaleX = UiScale.ScaleY = Math.Round(scale, 3);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _shell.Dialog is not null)
        {
            _shell.CancelTopDialog();
            e.Handled = true;
        }
        else if (e.Key == Key.Back && Keyboard.FocusedElement is not TextBox)
        {
            switch (_shell.Dialog)
            {
                case PinDialogViewModel pin:
                    pin.BackspaceCommand.Execute(null);
                    e.Handled = true;
                    break;
                case PayViewModel pay when pay.IsCash:
                    pay.BackspaceCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
        }
        else if (e.Key == Key.Enter && Keyboard.FocusedElement is not TextBox)
        {
            switch (_shell.Dialog)
            {
                case PinDialogViewModel pin:
                    pin.OkCommand.Execute(null);
                    e.Handled = true;
                    break;
                case PayViewModel pay when pay.FinishCommand.CanExecute(null):
                    pay.FinishCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
        }
    }

    /// <summary>Physical keyboard digits go to the PIN pad / pay amount when no text box has focus.</summary>
    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || string.IsNullOrEmpty(e.Text)) return;
        switch (_shell.Dialog)
        {
            case PinDialogViewModel pin:
                pin.TypeKey(e.Text[0]);
                e.Handled = true;
                break;
            case PayViewModel pay:
                pay.TypeKey(e.Text[0]);
                e.Handled = true;
                break;
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed) return;
        if (_shell.Sell.HasOrder || _shell.Dialog is PayViewModel)
        {
            e.Cancel = true;
            if (await _shell.Confirm("Close SnackPOS?", "There is an order that hasn't been paid yet. It will be lost.",
                    "Close anyway", "Keep selling", danger: true))
            {
                _closeConfirmed = true;
                Close();
            }
        }
    }
}
