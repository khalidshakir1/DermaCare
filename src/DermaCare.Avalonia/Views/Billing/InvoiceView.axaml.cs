using Avalonia.Controls;
using Avalonia.Input;
using DermaCare.Avalonia.ViewModels.Billing;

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
            CustomerNameBox.Focus();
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
        else if (e.Key == Key.Delete && DataContext is InvoiceViewModel vm && vm.SelectedLineItem is not null && LineItemsGrid.IsKeyboardFocusWithin)
        {
            vm.RemoveLineItemCommand.Execute(vm.SelectedLineItem);
            e.Handled = true;
        }
    }

    private void SearchResultsList_OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is InvoiceViewModel vm && vm.SelectedMedicine is not null)
        {
            vm.SelectSearchMedicineCommand.Execute(vm.SelectedMedicine);
            PosScanBox.Focus();
        }
    }
}
