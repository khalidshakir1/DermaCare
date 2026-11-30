using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.ViewModels.Inventory;

public class InventoryViewModel : ViewModelBase
{
    private readonly IInventoryService _inventoryService;
    private readonly ICurrentSession _session;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private string _searchQuery = string.Empty;
    private Medicine? _selectedMedicine;

    private string _medName = string.Empty;
    private string _medGeneric = string.Empty;
    private string _medCompany = string.Empty;
    private string _medBarcode = string.Empty;
    private string _medCategory = "Cream";
    private string _medUnit = "Tube";
    private int _medMinStock = 10;
    private decimal _medPurchasePrice;
    private decimal _medSellingPrice;

    private string _stockLookupText = string.Empty;
    private string? _selectedSupplierFilter;
    private string _batchNumber = string.Empty;
    private DateTime _expiryDate = DateTime.Today.AddMonths(12);
    private int _purchaseQuantity = 10;
    private decimal _batchPurchasePrice;
    private decimal _batchSellingPrice;
    private string _supplier = string.Empty;
    private string _batchNotes = string.Empty;

    private int _adjustQuantity = 1;
    private StockTransactionType _adjustType = StockTransactionType.Dispensed;
    private string _adjustNotes = string.Empty;

    private int _lowStockCount;
    private int _expiringCount;
    private decimal _totalStockValue;
    private string? _statusMessage;

    private readonly AsyncRelayCommand _updateMedicineCommand;
    private readonly AsyncRelayCommand _addStockCommand;
    private readonly AsyncRelayCommand _adjustStockCommand;

    public InventoryViewModel(IInventoryService inventoryService, ICurrentSession session)
    {
        _inventoryService = inventoryService;
        _session = session;

        Medicines = new ObservableCollection<Medicine>();
        FilteredStockMedicines = new ObservableCollection<Medicine>();
        Suppliers = new ObservableCollection<string>();
        ExpiringBatches = new ObservableCollection<MedicineBatch>();
        Transactions = new ObservableCollection<StockTransaction>();

        Categories = new[] { "Cream", "Ointment", "Gel", "Lotion", "Tablet", "Capsule", "Syrup", "Shampoo", "Injection", "Soap/Wash" };
        Units = new[] { "Tube", "Bottle", "Pack", "Strip", "Vial", "Pcs" };
        AdjustTypes = new[] { StockTransactionType.Dispensed, StockTransactionType.Returned, StockTransactionType.Adjusted, StockTransactionType.Expired };

        SearchCommand = new AsyncRelayCommand(LoadMedicinesAsync);
        LookupMedicineCommand = new AsyncRelayCommand(LookupMedicineAsync);
        AddMedicineCommand = new AsyncRelayCommand(AddMedicineAsync);
        _updateMedicineCommand = new AsyncRelayCommand(UpdateMedicineAsync, () => SelectedMedicine is not null);
        _addStockCommand = new AsyncRelayCommand(AddStockAsync, () => SelectedMedicine is not null);
        _adjustStockCommand = new AsyncRelayCommand(AdjustStockAsync, () => SelectedMedicine is not null);
        RefreshCommand = new AsyncRelayCommand(LoadAllAsync);

        _ = LoadAllAsync();
    }

    public ObservableCollection<Medicine> Medicines { get; }
    public ObservableCollection<Medicine> FilteredStockMedicines { get; }
    public ObservableCollection<string> Suppliers { get; }
    public ObservableCollection<MedicineBatch> ExpiringBatches { get; }
    public ObservableCollection<StockTransaction> Transactions { get; }

    public IReadOnlyList<string> Categories { get; }
    public IReadOnlyList<string> Units { get; }
    public IReadOnlyList<StockTransactionType> AdjustTypes { get; }
    public bool CanEditInventory => _session.IsAdmin;

    public string SearchQuery { get => _searchQuery; set => SetProperty(ref _searchQuery, value); }

    public Medicine? SelectedMedicine
    {
        get => _selectedMedicine;
        set
        {
            if (SetProperty(ref _selectedMedicine, value))
            {
                _updateMedicineCommand.NotifyCanExecuteChanged();
                _addStockCommand.NotifyCanExecuteChanged();
                _adjustStockCommand.NotifyCanExecuteChanged();

                if (value is not null)
                {
                    BatchPurchasePrice = value.PurchasePrice;
                    BatchSellingPrice = value.SellingPrice;
                    Supplier = value.Company ?? string.Empty;
                    MedName = value.Name;
                    MedGeneric = value.GenericName ?? string.Empty;
                    MedCompany = value.Company ?? string.Empty;
                    MedBarcode = value.Barcode ?? string.Empty;
                    MedCategory = value.Category;
                    MedUnit = value.Unit;
                    MedMinStock = value.MinStockLevel;
                    MedPurchasePrice = value.PurchasePrice;
                    MedSellingPrice = value.SellingPrice;
                }
            }
        }
    }

    public string MedName { get => _medName; set => SetProperty(ref _medName, value); }
    public string MedGeneric { get => _medGeneric; set => SetProperty(ref _medGeneric, value); }
    public string MedCompany { get => _medCompany; set => SetProperty(ref _medCompany, value); }
    public string MedBarcode { get => _medBarcode; set => SetProperty(ref _medBarcode, value); }
    public string MedCategory { get => _medCategory; set => SetProperty(ref _medCategory, value); }
    public string MedUnit { get => _medUnit; set => SetProperty(ref _medUnit, value); }
    public int MedMinStock { get => _medMinStock; set => SetProperty(ref _medMinStock, value); }
    public decimal MedPurchasePrice { get => _medPurchasePrice; set => SetProperty(ref _medPurchasePrice, value); }
    public decimal MedSellingPrice { get => _medSellingPrice; set => SetProperty(ref _medSellingPrice, value); }

    public string StockLookupText { get => _stockLookupText; set => SetProperty(ref _stockLookupText, value); }
    public string? SelectedSupplierFilter
    {
        get => _selectedSupplierFilter;
        set
        {
            if (SetProperty(ref _selectedSupplierFilter, value))
                RefreshFilteredStockMedicines();
        }
    }
    public string BatchNumber { get => _batchNumber; set => SetProperty(ref _batchNumber, value); }
    public DateTime ExpiryDate { get => _expiryDate; set => SetProperty(ref _expiryDate, value); }
    public int PurchaseQuantity { get => _purchaseQuantity; set => SetProperty(ref _purchaseQuantity, value); }
    public decimal BatchPurchasePrice { get => _batchPurchasePrice; set => SetProperty(ref _batchPurchasePrice, value); }
    public decimal BatchSellingPrice { get => _batchSellingPrice; set => SetProperty(ref _batchSellingPrice, value); }
    public string Supplier { get => _supplier; set => SetProperty(ref _supplier, value); }
    public string BatchNotes { get => _batchNotes; set => SetProperty(ref _batchNotes, value); }

    public int AdjustQuantity { get => _adjustQuantity; set => SetProperty(ref _adjustQuantity, value); }
    public StockTransactionType AdjustType { get => _adjustType; set => SetProperty(ref _adjustType, value); }
    public string AdjustNotes { get => _adjustNotes; set => SetProperty(ref _adjustNotes, value); }

    public int LowStockCount { get => _lowStockCount; private set => SetProperty(ref _lowStockCount, value); }
    public int ExpiringCount { get => _expiringCount; private set => SetProperty(ref _expiringCount, value); }
    public decimal TotalStockValue { get => _totalStockValue; private set => SetProperty(ref _totalStockValue, value); }
    public string? StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }

    public ICommand SearchCommand { get; }
    public ICommand LookupMedicineCommand { get; }
    public ICommand AddMedicineCommand { get; }
    public ICommand UpdateMedicineCommand => _updateMedicineCommand;
    public ICommand AddStockCommand => _addStockCommand;
    public ICommand AdjustStockCommand => _adjustStockCommand;
    public ICommand RefreshCommand { get; }

    private async Task LoadAllAsync()
    {
        if (!await _loadLock.WaitAsync(0)) return;
        try
        {
            await LoadMedicinesInternalAsync();
            var expiring = await _inventoryService.GetExpiringBatchesAsync(60);
            var transactions = await _inventoryService.GetTransactionsAsync();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                ExpiringBatches.Clear();
                foreach (var b in expiring)
                    ExpiringBatches.Add(b);
                ExpiringCount = ExpiringBatches.Count;

                Transactions.Clear();
                foreach (var t in transactions)
                    Transactions.Add(t);
            });
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private async Task LoadMedicinesAsync()
    {
        if (!await _loadLock.WaitAsync(0)) return;
        try
        {
            await LoadMedicinesInternalAsync();
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private async Task LoadMedicinesInternalAsync()
    {
        var list = await _inventoryService.GetMedicinesAsync(SearchQuery);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Medicines.Clear();
            foreach (var m in list)
                Medicines.Add(m);

            LowStockCount = Medicines.Count(m => m.CurrentStock <= m.MinStockLevel);
            TotalStockValue = Medicines.Sum(m => m.CurrentStock * m.PurchasePrice);

            var distinctSuppliers = Medicines
                .Select(m => m.Company?.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s)
                .ToList();

            Suppliers.Clear();
            foreach (var s in distinctSuppliers)
                Suppliers.Add(s!);

            RefreshFilteredStockMedicines();
        });
    }

    private void RefreshFilteredStockMedicines()
    {
        FilteredStockMedicines.Clear();
        var sup = SelectedSupplierFilter?.Trim();
        var items = string.IsNullOrWhiteSpace(sup)
            ? Medicines
            : Medicines.Where(m => !string.IsNullOrWhiteSpace(m.Company) && m.Company.Equals(sup, StringComparison.OrdinalIgnoreCase));

        foreach (var m in items)
            FilteredStockMedicines.Add(m);

        if (SelectedMedicine is null || !FilteredStockMedicines.Contains(SelectedMedicine))
            SelectedMedicine = FilteredStockMedicines.FirstOrDefault();
    }

    private async Task LookupMedicineAsync()
    {
        var query = StockLookupText?.Trim();
        if (string.IsNullOrWhiteSpace(query)) return;

        var byBarcode = await _inventoryService.GetMedicineByBarcodeAsync(query);
        if (byBarcode is not null)
        {
            var match = Medicines.FirstOrDefault(m => m.MedicineId == byBarcode.MedicineId);
            if (match is null)
            {
                await LoadMedicinesAsync();
                match = Medicines.FirstOrDefault(m => m.MedicineId == byBarcode.MedicineId);
            }
            SelectedMedicine = match ?? byBarcode;
            StatusMessage = $"Selected by barcode: {SelectedMedicine.Name} (Stock: {SelectedMedicine.CurrentStock}).";
            return;
        }

        var found = Medicines.FirstOrDefault(m =>
            m.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(m.GenericName) && m.GenericName.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(m.Barcode) && m.Barcode.Contains(query, StringComparison.OrdinalIgnoreCase)));

        if (found is not null)
        {
            SelectedMedicine = found;
            StatusMessage = $"Selected: {found.Name} (Stock: {found.CurrentStock}).";
        }
        else
        {
            StatusMessage = $"No medicine found matching '{query}'.";
        }
    }

    private async Task AddMedicineAsync()
    {
        var med = new Medicine
        {
            Name = MedName,
            GenericName = MedGeneric,
            Company = MedCompany,
            Barcode = MedBarcode,
            Category = MedCategory,
            Unit = MedUnit,
            MinStockLevel = MedMinStock,
            PurchasePrice = MedPurchasePrice,
            SellingPrice = MedSellingPrice
        };

        var result = await _inventoryService.SaveMedicineAsync(med);
        if (!result.Success)
        {
            StatusMessage = result.ErrorMessage;
            return;
        }

        MedName = string.Empty;
        MedGeneric = string.Empty;
        MedCompany = string.Empty;
        MedBarcode = string.Empty;
        MedPurchasePrice = 0;
        MedSellingPrice = 0;
        StatusMessage = $"Added medicine '{result.Data!.Name}'.";
        await LoadAllAsync();
    }

    private async Task UpdateMedicineAsync()
    {
        if (SelectedMedicine is null) return;
        SelectedMedicine.Name = MedName;
        SelectedMedicine.GenericName = MedGeneric;
        SelectedMedicine.Company = MedCompany;
        SelectedMedicine.Barcode = MedBarcode;
        SelectedMedicine.Category = MedCategory;
        SelectedMedicine.Unit = MedUnit;
        SelectedMedicine.MinStockLevel = MedMinStock;
        SelectedMedicine.PurchasePrice = MedPurchasePrice;
        SelectedMedicine.SellingPrice = MedSellingPrice;

        var result = await _inventoryService.SaveMedicineAsync(SelectedMedicine);
        StatusMessage = result.Success ? $"Updated '{result.Data!.Name}'." : result.ErrorMessage;
        await LoadAllAsync();
    }

    private async Task AddStockAsync()
    {
        if (SelectedMedicine is null) return;

        var userId = _session.CurrentUser?.UserId ?? 0;
        var result = await _inventoryService.AddStockPurchaseAsync(
            SelectedMedicine.MedicineId,
            BatchNumber,
            ExpiryDate,
            PurchaseQuantity,
            BatchPurchasePrice,
            BatchSellingPrice,
            Supplier,
            BatchNotes,
            userId);

        if (!result.Success)
        {
            StatusMessage = result.ErrorMessage;
            return;
        }

        BatchNumber = string.Empty;
        Supplier = string.Empty;
        BatchNotes = string.Empty;
        StockLookupText = string.Empty;
        StatusMessage = $"Added {PurchaseQuantity} {SelectedMedicine.Unit} to {SelectedMedicine.Name}.";
        await LoadAllAsync();
    }

    private async Task AdjustStockAsync()
    {
        if (SelectedMedicine is null) return;

        var userId = _session.CurrentUser?.UserId ?? 0;
        var result = await _inventoryService.AdjustOrDispenseAsync(
            SelectedMedicine.MedicineId,
            AdjustType,
            AdjustQuantity,
            AdjustNotes,
            userId);

        if (!result.Success)
        {
            StatusMessage = result.ErrorMessage;
            return;
        }

        AdjustNotes = string.Empty;
        StatusMessage = $"Recorded {AdjustType} ({AdjustQuantity}) for {SelectedMedicine.Name}.";
        await LoadAllAsync();
    }
}
