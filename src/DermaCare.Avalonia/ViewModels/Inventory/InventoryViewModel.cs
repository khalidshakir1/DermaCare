using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.Helpers;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;
using DermaCare.Data;

namespace DermaCare.Avalonia.ViewModels.Inventory;

public class BulkProductRow : ViewModelBase
{
    public int MedicineId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Company { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public int PackSize { get; set; } = 1;
    public decimal PurchasePrice { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal WholesalePrice { get; set; }
    public int CurrentStock { get; set; }
    public int MinStockLevel { get; set; }
    public int ReorderLevel { get; set; }
    public decimal MaxDiscountPercent { get; set; } = 100m;
    public string RackLocation { get; set; } = string.Empty;
}

public class HeldPurchaseDraft
{
    public string Title { get; set; } = string.Empty;
    public PurchaseRecord Record { get; set; } = new();
}

public class InventoryViewModel : ViewModelBase
{
    private readonly IInventoryService _inventoryService;
    private readonly ICurrentSession _session;
    private readonly PharmacyPosStore _posStore;
    private readonly DermaDbContext _db;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private string _searchQuery = string.Empty;
    private Medicine? _selectedMedicine;

    // Add / Edit Medicine fields
    private string _medName = string.Empty;
    private string _medGeneric = string.Empty;
    private string _medCompany = string.Empty;
    private string _medBarcode = string.Empty;
    private string _medCategory = "Cream";
    private string _medUnit = "Tube";
    private int _medPackSize = 1;
    private int _medMinStock = 10;
    private int _medReorderLevel = 20;
    private decimal _medPurchasePrice;
    private decimal _medSellingPrice;
    private decimal _medWholesalePrice;
    private decimal _medMaxDiscount = 100m;
    private string _medRackLocation = string.Empty;
    private string _medTaxCode = string.Empty;

    // Stock In (Quick Single Batch) fields
    private string _stockLookupText = string.Empty;
    private string? _selectedSupplierFilter;
    private string _batchNumber = string.Empty;
    private DateTime _expiryDate = DateTime.Today.AddMonths(12);
    private int _purchaseQuantity = 10;
    private decimal _batchPurchasePrice;
    private decimal _batchSellingPrice;
    private string _supplier = string.Empty;
    private string _batchNotes = string.Empty;

    // Purchase Invoice Entry fields
    private int _editingPurchaseId;
    private string _purchaseInvoiceNumber = string.Empty;
    private string _purchaseSupplier = string.Empty;
    private string _purchaseType = "Cash";
    private decimal _purchasePaidAmount;
    private decimal _purchaseFlatDiscount;
    private string _purchaseRemarks = string.Empty;
    private decimal _linePacks = 1m;
    private int _lineLooseHelper;
    private int _lineBonusUnits;
    private decimal _lineTradePrice;
    private decimal _lineSalePrice;
    private decimal _targetMarginPercent = 20m;
    private decimal _lineDiscountPercent;
    private decimal _lineTaxPercent;
    private decimal _flatTaxPercent;
    private string _lineBatchNumber = string.Empty;
    private DateTime _lineExpiryDate = DateTime.Today.AddMonths(12);
    private bool _showQuickNewItem;
    private int _holdCounter = 1;

    // Bulk Edit fields
    private string _bulkFilterQuery = string.Empty;

    // Purchase Order fields
    private PurchaseOrderMode _selectedPoMode = PurchaseOrderMode.ReorderLevel;
    private int _poMinStock;
    private int _poMaxStock = 20;
    private DateTime _poSalesFrom = DateTime.Today.AddDays(-30);
    private DateTime _poSalesTo = DateTime.Today;
    private int _poProjectionDays = 14;
    private bool _poIncludeZero;

    // Dispense / Adjust fields
    private int _adjustQuantity = 1;
    private StockTransactionType _adjustType = StockTransactionType.Dispensed;
    private string _adjustNotes = string.Empty;

    private int _lowStockCount;
    private int _expiringCount;
    private int _expiryAlertDays = 60;
    private decimal _totalStockValue;
    private string? _statusMessage;

    private readonly AsyncRelayCommand _updateMedicineCommand;
    private readonly AsyncRelayCommand _addStockCommand;
    private readonly AsyncRelayCommand _adjustStockCommand;

    public InventoryViewModel(
        IInventoryService inventoryService,
        ICurrentSession session,
        PharmacyPosStore posStore,
        DermaDbContext db)
    {
        _inventoryService = inventoryService;
        _session = session;
        _posStore = posStore;
        _db = db;

        Medicines = new ObservableCollection<Medicine>();
        FilteredStockMedicines = new ObservableCollection<Medicine>();
        Suppliers = new ObservableCollection<string>();
        ExpiringBatches = new ObservableCollection<MedicineBatch>();
        Transactions = new ObservableCollection<StockTransaction>();
        BulkRows = new ObservableCollection<BulkProductRow>();
        PurchaseLines = new ObservableCollection<PurchaseLineDraft>();
        PurchaseHistory = new ObservableCollection<PurchaseRecord>();
        HeldPurchases = new ObservableCollection<HeldPurchaseDraft>();
        PoRows = new ObservableCollection<PurchaseOrderItemRow>();

        Categories = new[] { "Cream", "Ointment", "Gel", "Lotion", "Tablet", "Capsule", "Syrup", "Shampoo", "Injection", "Soap/Wash" };
        Units = new[] { "Tube", "Bottle", "Pack", "Strip", "Vial", "Pcs" };
        AdjustTypes = new[] { StockTransactionType.Dispensed, StockTransactionType.Returned, StockTransactionType.Adjusted, StockTransactionType.Expired };
        PurchaseTypes = new[] { "Cash", "Credit" };
        PoModes = Enum.GetValues<PurchaseOrderMode>();

        SearchCommand = new AsyncRelayCommand(LoadMedicinesAsync);
        LookupMedicineCommand = new AsyncRelayCommand(LookupMedicineAsync);
        AddMedicineCommand = new AsyncRelayCommand(AddMedicineAsync);
        _updateMedicineCommand = new AsyncRelayCommand(UpdateMedicineAsync, () => SelectedMedicine is not null);
        _addStockCommand = new AsyncRelayCommand(AddStockAsync, () => SelectedMedicine is not null);
        _adjustStockCommand = new AsyncRelayCommand(AdjustStockAsync, () => SelectedMedicine is not null);
        RefreshCommand = new AsyncRelayCommand(LoadAllAsync);

        FilterBulkCommand = new RelayCommand(LoadBulkRows);
        SaveBulkCommand = new AsyncRelayCommand(SaveBulkRowsAsync);

        ConvertLooseToPacksCommand = new RelayCommand(() =>
        {
            if (SelectedMedicine is null) return;
            var meta = _posStore.GetItemMetadata(SelectedMedicine.MedicineId);
            LinePacks = PharmacyPosStore.LooseToFractionalPacks(LineLooseHelper, meta.PackSize);
        });
        ApplyMarginCommand = new RelayCommand(() =>
        {
            if (LineTradePrice > 0)
                LineSalePrice = Math.Round(LineTradePrice * (1m + TargetMarginPercent / 100m), 2);
        });
        AddPurchaseLineCommand = new RelayCommand(AddPurchaseLine);
        RemovePurchaseLineCommand = new RelayCommand<PurchaseLineDraft?>(l =>
        {
            if (l is not null)
            {
                PurchaseLines.Remove(l);
                OnPropertyChanged(nameof(PurchaseNetTotal));
            }
        });
        ApplyFlatTaxCommand = new RelayCommand(() =>
        {
            for (var i = 0; i < PurchaseLines.Count; i++)
            {
                var l = PurchaseLines[i];
                l.TaxPercent = FlatTaxPercent;
                PurchaseLines[i] = l;
            }
            OnPropertyChanged(nameof(PurchaseNetTotal));
        });
        HoldPurchaseCommand = new RelayCommand(HoldCurrentPurchase);
        ResumePurchaseCommand = new RelayCommand<HeldPurchaseDraft?>(ResumeHeldPurchase);
        SavePurchaseInvoiceCommand = new AsyncRelayCommand(SavePurchaseInvoiceAsync);
        LoadPurchaseForModifyCommand = new RelayCommand<PurchaseRecord?>(LoadPurchaseForModify);
        ToggleQuickNewItemCommand = new RelayCommand(() => ShowQuickNewItem = !ShowQuickNewItem);

        GeneratePoCommand = new AsyncRelayCommand(GeneratePoAsync);
        SavePoCommand = new RelayCommand(SavePo);

        _ = LoadAllAsync();
    }

    public ObservableCollection<Medicine> Medicines { get; }
    public ObservableCollection<Medicine> FilteredStockMedicines { get; }
    public ObservableCollection<string> Suppliers { get; }
    public ObservableCollection<MedicineBatch> ExpiringBatches { get; }
    public ObservableCollection<StockTransaction> Transactions { get; }
    public ObservableCollection<BulkProductRow> BulkRows { get; }
    public ObservableCollection<PurchaseLineDraft> PurchaseLines { get; }
    public ObservableCollection<PurchaseRecord> PurchaseHistory { get; }
    public ObservableCollection<HeldPurchaseDraft> HeldPurchases { get; }
    public ObservableCollection<PurchaseOrderItemRow> PoRows { get; }

    public IReadOnlyList<string> Categories { get; }
    public IReadOnlyList<string> Units { get; }
    public IReadOnlyList<StockTransactionType> AdjustTypes { get; }
    public IReadOnlyList<string> PurchaseTypes { get; }
    public IReadOnlyList<PurchaseOrderMode> PoModes { get; }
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
                OnPropertyChanged(nameof(SelectedPackSummary));

                if (value is not null)
                {
                    var meta = _posStore.GetItemMetadata(value.MedicineId, value.PurchasePrice);
                    BatchPurchasePrice = value.PurchasePrice;
                    BatchSellingPrice = value.SellingPrice;
                    LineTradePrice = value.PurchasePrice * meta.PackSize;
                    LineSalePrice = value.SellingPrice * meta.PackSize;
                    Supplier = value.Company ?? string.Empty;

                    MedName = value.Name;
                    MedGeneric = value.GenericName ?? string.Empty;
                    MedCompany = value.Company ?? string.Empty;
                    MedBarcode = value.Barcode ?? string.Empty;
                    MedCategory = value.Category;
                    MedUnit = value.Unit;
                    MedPackSize = meta.PackSize;
                    MedMinStock = value.MinStockLevel;
                    MedReorderLevel = meta.ReorderLevel;
                    MedPurchasePrice = value.PurchasePrice;
                    MedSellingPrice = value.SellingPrice;
                    MedWholesalePrice = meta.WholesalePrice;
                    MedMaxDiscount = meta.MaxDiscountPercent;
                    MedRackLocation = meta.RackLocation;
                    MedTaxCode = meta.TaxCode;
                }
            }
        }
    }

    public string SelectedPackSummary
    {
        get
        {
            if (SelectedMedicine is null) return "None selected";
            var meta = _posStore.GetItemMetadata(SelectedMedicine.MedicineId, SelectedMedicine.PurchasePrice);
            return $"{SelectedMedicine.Name} — {PharmacyPosStore.FormatPackAndLoose(SelectedMedicine.CurrentStock, meta.PackSize)} (Avg Cost: Rs. {meta.AverageCost:N2})";
        }
    }

    public string MedName { get => _medName; set => SetProperty(ref _medName, value); }
    public string MedGeneric { get => _medGeneric; set => SetProperty(ref _medGeneric, value); }
    public string MedCompany { get => _medCompany; set => SetProperty(ref _medCompany, value); }
    public string MedBarcode { get => _medBarcode; set => SetProperty(ref _medBarcode, value); }
    public string MedCategory { get => _medCategory; set => SetProperty(ref _medCategory, value); }
    public string MedUnit { get => _medUnit; set => SetProperty(ref _medUnit, value); }
    public int MedPackSize { get => _medPackSize; set => SetProperty(ref _medPackSize, value); }
    public int MedMinStock { get => _medMinStock; set => SetProperty(ref _medMinStock, value); }
    public int MedReorderLevel { get => _medReorderLevel; set => SetProperty(ref _medReorderLevel, value); }
    public decimal MedPurchasePrice { get => _medPurchasePrice; set => SetProperty(ref _medPurchasePrice, value); }
    public decimal MedSellingPrice { get => _medSellingPrice; set => SetProperty(ref _medSellingPrice, value); }
    public decimal MedWholesalePrice { get => _medWholesalePrice; set => SetProperty(ref _medWholesalePrice, value); }
    public decimal MedMaxDiscount { get => _medMaxDiscount; set => SetProperty(ref _medMaxDiscount, value); }
    public string MedRackLocation { get => _medRackLocation; set => SetProperty(ref _medRackLocation, value); }
    public string MedTaxCode { get => _medTaxCode; set => SetProperty(ref _medTaxCode, value); }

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

    // Purchase Invoice Properties
    public string PurchaseInvoiceNumber { get => _purchaseInvoiceNumber; set => SetProperty(ref _purchaseInvoiceNumber, value); }
    public string PurchaseSupplier { get => _purchaseSupplier; set => SetProperty(ref _purchaseSupplier, value); }
    public string PurchaseType { get => _purchaseType; set => SetProperty(ref _purchaseType, value); }
    public decimal PurchasePaidAmount { get => _purchasePaidAmount; set => SetProperty(ref _purchasePaidAmount, value); }
    public decimal PurchaseFlatDiscount
    {
        get => _purchaseFlatDiscount;
        set
        {
            if (SetProperty(ref _purchaseFlatDiscount, value))
                OnPropertyChanged(nameof(PurchaseNetTotal));
        }
    }
    public string PurchaseRemarks { get => _purchaseRemarks; set => SetProperty(ref _purchaseRemarks, value); }
    public decimal LinePacks { get => _linePacks; set => SetProperty(ref _linePacks, value); }
    public int LineLooseHelper { get => _lineLooseHelper; set => SetProperty(ref _lineLooseHelper, value); }
    public int LineBonusUnits { get => _lineBonusUnits; set => SetProperty(ref _lineBonusUnits, value); }
    public decimal LineTradePrice { get => _lineTradePrice; set => SetProperty(ref _lineTradePrice, value); }
    public decimal LineSalePrice { get => _lineSalePrice; set => SetProperty(ref _lineSalePrice, value); }
    public decimal TargetMarginPercent { get => _targetMarginPercent; set => SetProperty(ref _targetMarginPercent, value); }
    public decimal LineDiscountPercent { get => _lineDiscountPercent; set => SetProperty(ref _lineDiscountPercent, value); }
    public decimal LineTaxPercent { get => _lineTaxPercent; set => SetProperty(ref _lineTaxPercent, value); }
    public decimal FlatTaxPercent { get => _flatTaxPercent; set => SetProperty(ref _flatTaxPercent, value); }
    public string LineBatchNumber { get => _lineBatchNumber; set => SetProperty(ref _lineBatchNumber, value); }
    public DateTime LineExpiryDate { get => _lineExpiryDate; set => SetProperty(ref _lineExpiryDate, value); }
    public bool ShowQuickNewItem { get => _showQuickNewItem; set => SetProperty(ref _showQuickNewItem, value); }
    public bool HasHeldPurchases => HeldPurchases.Count > 0;
    public decimal PurchaseNetTotal => Math.Max(0m, PurchaseLines.Sum(l => l.LineNetAmount) - Math.Max(0m, PurchaseFlatDiscount));

    // Bulk Edit
    public string BulkFilterQuery { get => _bulkFilterQuery; set => SetProperty(ref _bulkFilterQuery, value); }

    // PO Generator
    public PurchaseOrderMode SelectedPoMode { get => _selectedPoMode; set => SetProperty(ref _selectedPoMode, value); }
    public int PoMinStock { get => _poMinStock; set => SetProperty(ref _poMinStock, value); }
    public int PoMaxStock { get => _poMaxStock; set => SetProperty(ref _poMaxStock, value); }
    public DateTime PoSalesFrom { get => _poSalesFrom; set => SetProperty(ref _poSalesFrom, value); }
    public DateTime PoSalesTo { get => _poSalesTo; set => SetProperty(ref _poSalesTo, value); }
    public int PoProjectionDays { get => _poProjectionDays; set => SetProperty(ref _poProjectionDays, value); }
    public bool PoIncludeZero { get => _poIncludeZero; set => SetProperty(ref _poIncludeZero, value); }

    public int AdjustQuantity { get => _adjustQuantity; set => SetProperty(ref _adjustQuantity, value); }
    public StockTransactionType AdjustType { get => _adjustType; set => SetProperty(ref _adjustType, value); }
    public string AdjustNotes { get => _adjustNotes; set => SetProperty(ref _adjustNotes, value); }

    public int LowStockCount { get => _lowStockCount; private set => SetProperty(ref _lowStockCount, value); }
    public int ExpiringCount { get => _expiringCount; private set => SetProperty(ref _expiringCount, value); }
    public int ExpiryAlertDays { get => _expiryAlertDays; private set => SetProperty(ref _expiryAlertDays, value); }
    public decimal TotalStockValue { get => _totalStockValue; private set => SetProperty(ref _totalStockValue, value); }
    public string? StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }

    public ICommand SearchCommand { get; }
    public ICommand LookupMedicineCommand { get; }
    public ICommand AddMedicineCommand { get; }
    public ICommand UpdateMedicineCommand => _updateMedicineCommand;
    public ICommand AddStockCommand => _addStockCommand;
    public ICommand AdjustStockCommand => _adjustStockCommand;
    public ICommand RefreshCommand { get; }
    public ICommand FilterBulkCommand { get; }
    public ICommand SaveBulkCommand { get; }
    public ICommand ConvertLooseToPacksCommand { get; }
    public ICommand ApplyMarginCommand { get; }
    public ICommand AddPurchaseLineCommand { get; }
    public ICommand RemovePurchaseLineCommand { get; }
    public ICommand ApplyFlatTaxCommand { get; }
    public ICommand HoldPurchaseCommand { get; }
    public ICommand ResumePurchaseCommand { get; }
    public ICommand SavePurchaseInvoiceCommand { get; }
    public ICommand LoadPurchaseForModifyCommand { get; }
    public ICommand ToggleQuickNewItemCommand { get; }
    public ICommand GeneratePoCommand { get; }
    public ICommand SavePoCommand { get; }

    private async Task LoadAllAsync()
    {
        if (!await _loadLock.WaitAsync(0)) return;
        try
        {
            var settings = _posStore.GetSettings();
            ExpiryAlertDays = settings.ExpiryAlertDaysAhead;

            await LoadMedicinesInternalAsync();
            var expiring = await _inventoryService.GetExpiringBatchesAsync(ExpiryAlertDays);
            var transactions = await _inventoryService.GetTransactionsAsync();
            var history = _posStore.GetPurchaseHistory();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                ExpiringBatches.Clear();
                foreach (var b in expiring)
                    ExpiringBatches.Add(b);
                ExpiringCount = ExpiringBatches.Count;

                Transactions.Clear();
                foreach (var t in transactions)
                    Transactions.Add(t);

                PurchaseHistory.Clear();
                foreach (var h in history)
                    PurchaseHistory.Add(h);

                LoadBulkRows();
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
            OnPropertyChanged(nameof(SelectedPackSummary));
        });
    }

    private void LoadBulkRows()
    {
        BulkRows.Clear();
        var metaMap = _posStore.GetAllItemMetadata();
        var q = BulkFilterQuery?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(q)
            ? Medicines
            : Medicines.Where(m =>
                m.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(m.Company) && m.Company.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(m.Category) && m.Category.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(m.GenericName) && m.GenericName.Contains(q, StringComparison.OrdinalIgnoreCase)));

        foreach (var m in filtered)
        {
            metaMap.TryGetValue(m.MedicineId, out var meta);
            BulkRows.Add(new BulkProductRow
            {
                MedicineId = m.MedicineId,
                Name = m.Name,
                Company = m.Company ?? string.Empty,
                Category = m.Category,
                PackSize = meta?.PackSize ?? 1,
                PurchasePrice = m.PurchasePrice,
                SellingPrice = m.SellingPrice,
                WholesalePrice = meta?.WholesalePrice ?? 0m,
                CurrentStock = m.CurrentStock,
                MinStockLevel = m.MinStockLevel,
                ReorderLevel = meta?.ReorderLevel ?? 20,
                MaxDiscountPercent = meta?.MaxDiscountPercent ?? 100m,
                RackLocation = meta?.RackLocation ?? string.Empty
            });
        }
    }

    private async Task SaveBulkRowsAsync()
    {
        try
        {
            var updated = 0;
            foreach (var row in BulkRows)
            {
                var med = await _db.Medicines.FindAsync(row.MedicineId);
                if (med is null) continue;
                med.PurchasePrice = row.PurchasePrice;
                med.SellingPrice = row.SellingPrice;
                med.CurrentStock = row.CurrentStock;
                med.MinStockLevel = row.MinStockLevel;

                var meta = _posStore.GetItemMetadata(row.MedicineId, row.PurchasePrice);
                meta.PackSize = Math.Max(1, row.PackSize);
                meta.WholesalePrice = row.WholesalePrice;
                meta.ReorderLevel = row.ReorderLevel;
                meta.MaxDiscountPercent = row.MaxDiscountPercent;
                meta.RackLocation = row.RackLocation;
                _posStore.SaveItemMetadata(meta);
                updated++;
            }

            await _db.SaveChangesAsync();
            StatusMessage = $"Saved bulk updates for {updated} products.";
            await LoadAllAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Bulk save failed: {ex.Message}";
        }
    }

    private void AddPurchaseLine()
    {
        if (SelectedMedicine is null || LinePacks <= 0)
        {
            StatusMessage = "Select a medicine and enter Pack Qty > 0.";
            return;
        }

        var meta = _posStore.GetItemMetadata(SelectedMedicine.MedicineId, SelectedMedicine.PurchasePrice);
        PurchaseLines.Add(new PurchaseLineDraft
        {
            MedicineId = SelectedMedicine.MedicineId,
            MedicineName = SelectedMedicine.Name,
            PackSize = meta.PackSize,
            Packs = LinePacks,
            BonusUnits = Math.Max(0, LineBonusUnits),
            TradePrice = LineTradePrice,
            SalePrice = LineSalePrice,
            DiscountPercent = LineDiscountPercent,
            TaxPercent = LineTaxPercent,
            BatchNumber = LineBatchNumber,
            ExpiryDate = LineExpiryDate
        });

        LineBonusUnits = 0;
        LineBatchNumber = string.Empty;
        OnPropertyChanged(nameof(PurchaseNetTotal));
        StatusMessage = $"Added {SelectedMedicine.Name} to purchase draft.";
    }

    private void HoldCurrentPurchase()
    {
        if (PurchaseLines.Count == 0)
        {
            StatusMessage = "Add purchase items before holding.";
            return;
        }

        var title = string.IsNullOrWhiteSpace(PurchaseInvoiceNumber)
            ? $"Hold #{_holdCounter++} ({PurchaseLines.Count})"
            : $"{PurchaseInvoiceNumber} ({PurchaseLines.Count})";

        HeldPurchases.Add(new HeldPurchaseDraft
        {
            Title = title,
            Record = new PurchaseRecord
            {
                PurchaseId = _editingPurchaseId,
                InvoiceNumber = PurchaseInvoiceNumber,
                SupplierName = PurchaseSupplier,
                PurchaseType = PurchaseType,
                PaidAmount = PurchasePaidAmount,
                FlatDiscount = PurchaseFlatDiscount,
                Remarks = PurchaseRemarks,
                Items = PurchaseLines.ToList()
            }
        });

        _editingPurchaseId = 0;
        PurchaseInvoiceNumber = string.Empty;
        PurchaseSupplier = string.Empty;
        PurchasePaidAmount = 0m;
        PurchaseFlatDiscount = 0m;
        PurchaseRemarks = string.Empty;
        PurchaseLines.Clear();
        OnPropertyChanged(nameof(HasHeldPurchases));
        OnPropertyChanged(nameof(PurchaseNetTotal));
        StatusMessage = $"Purchase held as '{title}'.";
    }

    private void ResumeHeldPurchase(HeldPurchaseDraft? held)
    {
        if (held is null) return;
        HeldPurchases.Remove(held);
        LoadPurchaseForModify(held.Record);
        OnPropertyChanged(nameof(HasHeldPurchases));
    }

    private void LoadPurchaseForModify(PurchaseRecord? record)
    {
        if (record is null) return;
        _editingPurchaseId = record.PurchaseId;
        PurchaseInvoiceNumber = record.InvoiceNumber;
        PurchaseSupplier = record.SupplierName;
        PurchaseType = record.PurchaseType;
        PurchasePaidAmount = record.PaidAmount;
        PurchaseFlatDiscount = record.FlatDiscount;
        PurchaseRemarks = record.Remarks;

        PurchaseLines.Clear();
        foreach (var l in record.Items)
            PurchaseLines.Add(l);

        OnPropertyChanged(nameof(PurchaseNetTotal));
        StatusMessage = record.PurchaseId > 0
            ? $"Loaded purchase '{record.InvoiceNumber}' for modification."
            : $"Resumed held purchase '{record.InvoiceNumber}'.";
    }

    private async Task SavePurchaseInvoiceAsync()
    {
        try
        {
            var record = new PurchaseRecord
            {
                PurchaseId = _editingPurchaseId,
                InvoiceNumber = PurchaseInvoiceNumber,
                SupplierName = PurchaseSupplier,
                PurchaseType = PurchaseType,
                PaidAmount = PurchasePaidAmount,
                FlatDiscount = PurchaseFlatDiscount,
                Remarks = PurchaseRemarks,
                Items = PurchaseLines.ToList()
            };

            var res = await _posStore.SavePurchaseAsync(_db, _inventoryService, record, _session.CurrentUser?.UserId ?? 0);
            if (!res.Success)
            {
                StatusMessage = res.ErrorMessage;
                return;
            }

            _editingPurchaseId = 0;
            PurchaseInvoiceNumber = string.Empty;
            PurchasePaidAmount = 0m;
            PurchaseFlatDiscount = 0m;
            PurchaseRemarks = string.Empty;
            PurchaseLines.Clear();
            OnPropertyChanged(nameof(PurchaseNetTotal));
            StatusMessage = $"Saved Purchase {res.Data!.InvoiceNumber} ({res.Data.GrnNumber}).";
            await LoadAllAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not save purchase: {ex.Message}";
        }
    }

    private async Task GeneratePoAsync()
    {
        try
        {
            var rows = await _posStore.GeneratePurchaseOrderRowsAsync(
                _db,
                SelectedPoMode,
                PoMinStock,
                PoMaxStock,
                PoSalesFrom,
                PoSalesTo,
                PoProjectionDays,
                PoIncludeZero);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                PoRows.Clear();
                foreach (var r in rows)
                    PoRows.Add(r);
                StatusMessage = $"Generated {PoRows.Count} PO rows ({SelectedPoMode}).";
            });
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not generate PO: {ex.Message}";
        }
    }

    private void SavePo()
    {
        try
        {
            var poNumber = _posStore.SavePurchaseOrder(SelectedPoMode, PoRows);
            StatusMessage = $"Saved Purchase Order {poNumber}.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not save PO: {ex.Message}";
        }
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
        if (!result.Success || result.Data is null)
        {
            StatusMessage = result.ErrorMessage;
            return;
        }

        _posStore.SaveItemMetadata(new ItemMetadata
        {
            MedicineId = result.Data.MedicineId,
            PackSize = Math.Max(1, MedPackSize),
            WholesalePrice = MedWholesalePrice,
            AverageCost = MedPurchasePrice,
            MaxDiscountPercent = MedMaxDiscount,
            ReorderLevel = MedReorderLevel,
            RackLocation = MedRackLocation,
            TaxCode = MedTaxCode
        });

        MedName = string.Empty;
        MedGeneric = string.Empty;
        MedCompany = string.Empty;
        MedBarcode = string.Empty;
        MedPurchasePrice = 0;
        MedSellingPrice = 0;
        ShowQuickNewItem = false;
        StatusMessage = $"Added medicine '{result.Data.Name}'.";
        await LoadAllAsync();
        SelectedMedicine = Medicines.FirstOrDefault(m => m.MedicineId == result.Data.MedicineId);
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
        if (result.Success && result.Data is not null)
        {
            var existingMeta = _posStore.GetItemMetadata(result.Data.MedicineId, MedPurchasePrice);
            existingMeta.PackSize = Math.Max(1, MedPackSize);
            existingMeta.WholesalePrice = MedWholesalePrice;
            existingMeta.ReorderLevel = MedReorderLevel;
            existingMeta.MaxDiscountPercent = MedMaxDiscount;
            existingMeta.RackLocation = MedRackLocation;
            existingMeta.TaxCode = MedTaxCode;
            _posStore.SaveItemMetadata(existingMeta);
        }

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
