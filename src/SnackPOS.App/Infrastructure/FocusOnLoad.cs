using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SnackPOS.App.Infrastructure;

/// <summary>infra:FocusOnLoad.Enabled="True" puts the cursor in a text box as soon as it appears.</summary>
public static class FocusOnLoad
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(FocusOnLoad), new PropertyMetadata(false, OnChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement fe && e.NewValue is true)
        {
            fe.Loaded += (_, _) =>
            {
                fe.Focus();
                Keyboard.Focus(fe);
                if (fe is TextBox tb) tb.SelectAll();
            };
        }
    }
}
