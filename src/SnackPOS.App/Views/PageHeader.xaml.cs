using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SnackPOS.App.ViewModels;

namespace SnackPOS.App.Views;

public partial class PageHeader : UserControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(PageHeader), new PropertyMetadata(""));

    /// <summary>What "Back" does. When not set, Back goes to the "More" menu (or is hidden on "More" itself).</summary>
    public static readonly DependencyProperty BackCommandProperty =
        DependencyProperty.Register(nameof(BackCommand), typeof(ICommand), typeof(PageHeader), new PropertyMetadata(null));

    public PageHeader()
    {
        InitializeComponent();
        Loaded += (_, _) =>
            BackButton.Visibility = BackCommand is null && DataContext is MoreViewModel ? Visibility.Collapsed : Visibility.Visible;
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public ICommand? BackCommand
    {
        get => (ICommand?)GetValue(BackCommandProperty);
        set => SetValue(BackCommandProperty, value);
    }

    private ShellViewModel? Shell => Window.GetWindow(this)?.DataContext as ShellViewModel;

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (BackCommand is { } cmd)
        {
            if (cmd.CanExecute(null)) cmd.Execute(null);
        }
        else if (Shell is { } shell)
        {
            shell.Navigate(new MoreViewModel(shell.Context, shell));
        }
    }

    private void OnSell(object sender, RoutedEventArgs e) => Shell?.GoToSell();
}
