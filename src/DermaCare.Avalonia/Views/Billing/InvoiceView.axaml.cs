using Avalonia.Controls;
using Avalonia.Input;

namespace DermaCare.Avalonia.Views.Billing;

public partial class InvoiceView : UserControl
{
    public InvoiceView()
    {
        InitializeComponent();
        KeyDown += OnPosKeyDown;
    }

    private void OnPosKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2 || (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control)))
        {
            PosScanBox.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.F4)
        {
            PatientComboBox.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.F8)
        {
            PayNowBox.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.F9)
        {
            BillDiscountBox.Focus();
            e.Handled = true;
        }
    }
}
