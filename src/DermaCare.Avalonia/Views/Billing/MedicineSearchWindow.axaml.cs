using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DermaCare.Avalonia.ViewModels.Billing;

namespace DermaCare.Avalonia.Views.Billing;

public partial class MedicineSearchWindow : Window
{
    private readonly List<MedicineSearchDetailRow> _allRows;
    private List<MedicineSearchDetailRow> _filtered = new();

    public MedicineSearchDetailRow? SelectedRow { get; private set; }
    public int SelectedQuantity { get; private set; } = 1;

    public MedicineSearchWindow()
    {
        _allRows = new List<MedicineSearchDetailRow>();
        InitializeComponent();
    }

    public MedicineSearchWindow(List<MedicineSearchDetailRow> rows, string? initialFilter = null)
    {
        _allRows = rows;
        InitializeComponent();
        FilterBox.Text = initialFilter ?? string.Empty;
        ApplyFilter();
        Opened += (_, _) => FilterBox.Focus();
    }

    private void ApplyFilter()
    {
        var q = FilterBox.Text?.Trim() ?? string.Empty;
        _filtered = string.IsNullOrWhiteSpace(q)
            ? _allRows.ToList()
            : _allRows.Where(r =>
                r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.GenericName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Company.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.BatchNumber.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(r.Medicine.Barcode) && r.Medicine.Barcode.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();

        ResultsGrid.ItemsSource = _filtered;
        if (_filtered.Count > 0)
            ResultsGrid.SelectedItem = _filtered[0];

        CountLabel.Text = $"{_filtered.Count} medicine(s) found";
    }

    private void FilterBox_OnTextChanged(object? sender, TextChangedEventArgs e) => ApplyFilter();

    private void FilterBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && _filtered.Count > 0)
        {
            var idx = ResultsGrid.SelectedIndex;
            ResultsGrid.SelectedIndex = Math.Min(_filtered.Count - 1, idx + 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && _filtered.Count > 0)
        {
            var idx = ResultsGrid.SelectedIndex;
            ResultsGrid.SelectedIndex = Math.Max(0, idx - 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            ConfirmSelection();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void ResultsGrid_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ConfirmSelection();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void ResultsGrid_OnDoubleTapped(object? sender, TappedEventArgs e) => ConfirmSelection();
    private void AddSelected_OnClick(object? sender, RoutedEventArgs e) => ConfirmSelection();
    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();

    private void ConfirmSelection()
    {
        if (ResultsGrid.SelectedItem is not MedicineSearchDetailRow row) return;
        SelectedRow = row;
        SelectedQuantity = int.TryParse(QtyBox.Text, out var qty) && qty > 0 ? qty : 1;
        Close();
    }
}
