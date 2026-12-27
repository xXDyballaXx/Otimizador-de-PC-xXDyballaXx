using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace xXDyballaXx.App;

public partial class ConfirmWindow : Window
{
    public ConfirmWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is ConfirmRequest { OnlyOk: true }) CancelButton.Visibility = Visibility.Collapsed;
            else CancelButton.Focus(); // Enter por engano não confirma
        };
    }
    void Ok(object sender, RoutedEventArgs e) => DialogResult = true;
}

/// <summary>Mostra o elemento só quando há texto ou objeto.</summary>
public sealed class NotNull : IValueConverter
{
    public static readonly NotNull Instance = new();
    public object Convert(object? value, Type t, object? p, CultureInfo c) => value is null or "" ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}
