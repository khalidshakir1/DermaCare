using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DermaCare.Avalonia.ViewModels.Billing;

namespace DermaCare.Avalonia.Views.Billing;

public partial class InvoiceView : UserControl
{
    public InvoiceView()
    {
        InitializeComponent();
        KeyDown += OnPosKeyDown;
        Loaded += (_, _) => PosScanBox.Focus();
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

    private async void PosScanBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not InvoiceViewModel vm) return;

        if (e.Key == Key.Tab && !string.IsNullOrWhiteSpace(vm.PosScanText))
        {
            if (await vm.TryScanBarcodeAsync(vm.PosScanText))
            {
                e.Handled = true;
                PosScanBox.Focus();
            }
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (await vm.TryScanBarcodeAsync(vm.PosScanText))
            {
                PosScanBox.Focus();
                return;
            }
            if (vm.Medicines.Count == 1)
            {
                vm.ScanOrSearchMedicineCommand.Execute(null);
                PosScanBox.Focus();
                return;
            }
            await OpenMedicineSearchModalAsync(vm, vm.PosScanText);
        }
    }

    private async void OpenMedicineSearch_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InvoiceViewModel vm)
            await OpenMedicineSearchModalAsync(vm, vm.PosScanText);
    }

    private async System.Threading.Tasks.Task OpenMedicineSearchModalAsync(InvoiceViewModel vm, string? initialFilter)
    {
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;

        var rows = await vm.BuildMedicineSearchRowsAsync(initialFilter);
        var dlg = new MedicineSearchWindow(rows, initialFilter);
        await dlg.ShowDialog(owner);

        if (dlg.SelectedRow is not null)
        {
            vm.MedicineQuantity = dlg.SelectedQuantity;
            vm.SelectSearchMedicineCommand.Execute(dlg.SelectedRow.Medicine);
            PosScanBox.Focus();
        }
    }

    private async void OpenSaleHistory_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not InvoiceViewModel vm) return;
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;

        await vm.RefreshBillsAsync();
        var dlg = new SaleHistoryWindow(vm);
        await dlg.ShowDialog(owner);
    }

    private void ItemDiscountBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InvoiceViewModel vm && vm.SelectedLineItem is not null)
            vm.ApplyItemDiscountCommand.Execute(null);
    }
}
