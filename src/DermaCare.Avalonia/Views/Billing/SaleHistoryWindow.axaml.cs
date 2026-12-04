using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.ViewModels.Billing;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.Views.Billing;

public partial class SaleHistoryWindow : Window
{
    private readonly InvoiceViewModel? _vm;
    private List<Invoice> _allBills = new();

    public SaleHistoryWindow()
    {
        InitializeComponent();
    }

    public SaleHistoryWindow(InvoiceViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        LoadBills();
    }

    private void LoadBills()
    {
        if (_vm is null) return;
        _allBills = _vm.AllLoadedInvoices.ToList();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var q = SearchBox.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(q)
            ? _allBills
            : _allBills.Where(i =>
                i.BillNumber.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.DisplayCustomerName.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        BillsGrid.ItemsSource = filtered;
        if (filtered.Count > 0)
            BillsGrid.SelectedItem = filtered[0];
        StatusLabel.Text = $"{filtered.Count} bill(s) shown. Returned/Cancelled bills are highlighted in red.";
    }

    private void SearchBox_OnTextChanged(object? sender, TextChangedEventArgs e) => ApplyFilter();

    private void BillsGrid_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (BillsGrid.SelectedItem is Invoice inv)
        {
            BillItemsGrid.ItemsSource = inv.Items;
            if (_vm is not null)
                _vm.SelectedInvoice = inv;
        }
        else
        {
            BillItemsGrid.ItemsSource = null;
        }
    }

    private void BillsGrid_OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is Invoice inv &&
            (inv.Status == InvoiceStatus.Void ||
             (!string.IsNullOrWhiteSpace(inv.Notes) && inv.Notes.Contains("RETURN", StringComparison.OrdinalIgnoreCase))))
        {
            e.Row.Background = SolidColorBrush.Parse("#FFEBEE");
            e.Row.Foreground = SolidColorBrush.Parse("#B71C1C");
        }
        else
        {
            e.Row.Background = Brushes.Transparent;
        }
    }

    private void ViewSlip_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not null && BillsGrid.SelectedItem is Invoice inv)
        {
            _vm.SelectedInvoice = inv;
            _vm.PrintBillCommand.Execute(null);
        }
    }

    private void PrintBill_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not null && BillsGrid.SelectedItem is Invoice inv)
        {
            _vm.SelectedInvoice = inv;
            _vm.DirectPrintBillCommand.Execute(null);
        }
    }

    private async void ExportPdf_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || BillsGrid.SelectedItem is not Invoice inv) return;
        _vm.SelectedInvoice = inv;
        await ((IAsyncRelayCommand)_vm.ExportPdfCommand).ExecuteAsync(null);
        if (!string.IsNullOrWhiteSpace(_vm.StatusMessage))
            StatusLabel.Text = _vm.StatusMessage;
    }

    private void CopyBill_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || BillsGrid.SelectedItem is not Invoice inv) return;
        _vm.SelectedInvoice = inv;
        _vm.CopyRepeatBillCommand.Execute(null);
        Close();
    }

    private async void RecordPayment_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || BillsGrid.SelectedItem is not Invoice inv) return;
        var targetId = inv.InvoiceId;
        _vm.SelectedInvoice = inv;
        await ((IAsyncRelayCommand)_vm.RecordPaymentCommand).ExecuteAsync(null);
        await _vm.RefreshBillsAsync();
        LoadBills();
        var updated = _allBills.FirstOrDefault(b => b.InvoiceId == targetId);
        if (updated is not null)
            BillsGrid.SelectedItem = updated;
        StatusLabel.Text = _vm.StatusMessage ?? "Payment recorded.";
    }

    private async void ReturnBill_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || BillsGrid.SelectedItem is not Invoice inv) return;
        _vm.SelectedInvoice = inv;
        await ((IAsyncRelayCommand)_vm.ReturnSelectedBillCommand).ExecuteAsync(null);
        await _vm.RefreshBillsAsync();
        LoadBills();
        StatusLabel.Text = _vm.StatusMessage ?? "Bill returned and stock restored.";
    }

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();
}
