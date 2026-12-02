using Avalonia.Controls;
using Avalonia.Input;
using DermaCare.Avalonia.ViewModels.Inventory;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.Views.Inventory;

public partial class InventoryView : UserControl
{
    public InventoryView()
    {
        InitializeComponent();
    }

    private void StockSearchResultsList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is InventoryViewModel vm &&
            sender is ListBox list &&
            list.SelectedItem is Medicine med)
        {
            vm.SelectStockSuggestionCommand.Execute(med);
        }
    }

    private void StockSearchResultsList_OnTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is InventoryViewModel vm &&
            sender is ListBox list &&
            list.SelectedItem is Medicine med)
        {
            vm.SelectStockSuggestionCommand.Execute(med);
        }
    }
}
