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

namespace DermaCare.Avalonia.ViewModels.Billing;

public class HeldBillDraft
{
    public string Title { get; set; } = string.Empty;
    public int? PatientId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? Notes { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal DiscountPercent { get; set; }
    public string? DiscountReason { get; set; }
    public List<InvoiceItem> Items { get; set; } = new();
}

public class MedicineSearchDetailRow
{
    public Medicine Medicine { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string GenericName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Company { get; set; } = string.Empty;
    public int PackSize { get; set; } = 1;
    public int CurrentStock { get; set; }
    public decimal SellingPrice { get; set; }
    public string BatchNumber { get; set; } = "-";
    public string ExpiryText { get; set; } = "-";
    public string RackLocation { get; set; } = string.Empty;
}

public class InvoiceViewModel : ViewModelBase
{
    private readonly IBillingService _billingService;
    private readonly IInventoryService _inventoryService;
    private readonly IPatientService _patientService;
    private readonly ICurrentSession _session;
    private readonly IFileDialogService _fileDialogService;
    private readonly PharmacyPosStore _posStore;
    private readonly PosDraftState _draftState;
    private readonly DermaDbContext _db;
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private bool _isRestoringDraft;

    private List<Invoice> _allRecentInvoices = new();
    private List<Medicine> _allMedicines = new();
    private Dictionary<int, ItemMetadata> _itemMeta = new();
    private AppPosSettings _settings = new();

    private Patient? _selectedPatient;
    private string? _customerName;
    private string? _customerPhone;
    private string? _billSearch;
    private string? _posScanText;
    private bool _usePrefixSearch;
    private bool _inStockOnly;
    private bool _isReturnWithoutReceiptMode;
    private string _returnReason = string.Empty;

    private ServiceItem? _selectedService;
    private Medicine? _selectedMedicine;
    private int _serviceQuantity = 1;
    private int _medicineQuantity = 1;
    private decimal _consultationFee = 2500m;
    private string _customDescription = string.Empty;
    private decimal _customPrice;
    private int _customQuantity = 1;
    private string? _notes;
    private decimal _discountAmount;
    private decimal _discountPercent;
    private string? _discountReason;
    private InvoiceItem? _selectedLineItem;
    private decimal _itemDiscountAmount;
    private decimal _itemDiscountPercent;
    private decimal _initialPaymentAmount;
    private PaymentMethod _initialPaymentMethod = PaymentMethod.Cash;
    private decimal _paymentAmount;
    private PaymentMethod _paymentMethod = PaymentMethod.Cash;
    private Invoice? _selectedInvoice;
    private string? _statusMessage;
    private int? _preselectedPatientId;
    private decimal? _lastCashTendered;
    private string? _lastCustomerPhone;
    private int _holdCounter = 1;

    private readonly RelayCommand _applyItemDiscountCommand;
    private readonly AsyncRelayCommand _recordPaymentCommand;
    private readonly AsyncRelayCommand _printBillCommand;
    private readonly AsyncRelayCommand _directPrintBillCommand;
    private readonly AsyncRelayCommand _exportPdfCommand;
    private readonly RelayCommand _copyRepeatBillCommand;
    private readonly AsyncRelayCommand _returnSelectedBillCommand;

    public InvoiceViewModel(
        IBillingService billingService,
        IInventoryService inventoryService,
        IPatientService patientService,
        ICurrentSession session,
        IFileDialogService fileDialogService,
        PharmacyPosStore posStore,
        PosDraftState draftState,
        DermaDbContext db)
    {
        _billingService = billingService;
        _inventoryService = inventoryService;
        _patientService = patientService;
        _session = session;
        _fileDialogService = fileDialogService;
        _posStore = posStore;
        _draftState = draftState;
        _db = db;

        Patients = new ObservableCollection<Patient>();
        Services = new ObservableCollection<ServiceItem>();
        Medicines = new ObservableCollection<Medicine>();
        LineItems = new ObservableCollection<InvoiceItem>();
        Invoices = new ObservableCollection<Invoice>();
        HeldBills = new ObservableCollection<HeldBillDraft>();
        ReturnLines = new ObservableCollection<SaleReturnLine>();
        PaymentMethods = new[]
        {
            PaymentMethod.Cash,
            PaymentMethod.Card,
            PaymentMethod.EasyPaisa,
            PaymentMethod.JazzCash,
            PaymentMethod.BankTransfer
        };

        AddConsultationCommand = new RelayCommand(AddConsultation);
        AddServiceCommand = new RelayCommand(AddService);
        AddMedicineCommand = new RelayCommand(AddMedicine);
        ScanOrSearchMedicineCommand = new RelayCommand(ScanOrSearchMedicine);
        SelectSearchMedicineCommand = new RelayCommand<Medicine?>(med =>
        {
            if (med is not null)
            {
                AddOrIncrementMedicine(med, 1);
                PosScanText = string.Empty;
            }
        });
        DismissSearchDropdownCommand = new RelayCommand(() => PosScanText = string.Empty);
        SelectNextSearchResultCommand = new RelayCommand(() => MoveSearchSelection(1));
        SelectPrevSearchResultCommand = new RelayCommand(() => MoveSearchSelection(-1));
        AddCustomItemCommand = new RelayCommand(AddCustomItem);
        IncrementLineItemCommand = new RelayCommand<InvoiceItem?>(IncrementLineItem);
        DecrementLineItemCommand = new RelayCommand<InvoiceItem?>(DecrementLineItem);
        ApplyFullPackCommand = new RelayCommand(ApplyFullPackToSelectedOrLast);
        RemoveLineItemCommand = new RelayCommand<InvoiceItem?>(RemoveLineItem);
        ClearBillCommand = new RelayCommand(ClearDraft);
        HoldCurrentBillCommand = new RelayCommand(HoldCurrentBill);
        ResumeHeldBillCommand = new RelayCommand<HeldBillDraft?>(ResumeHeldBill);
        _applyItemDiscountCommand = new RelayCommand(ApplyItemDiscount, () => SelectedLineItem is not null);
        ApplyFullDiscountCommand = new RelayCommand(() =>
        {
            DiscountAmount = 0m;
            DiscountPercent = 100m;
            if (string.IsNullOrWhiteSpace(DiscountReason))
                DiscountReason = "Full Discount (Dr. Reference)";
        });
        ApplyPercentPresetCommand = new RelayCommand<string?>(p =>
        {
            if (decimal.TryParse(p, out var pct))
            {
                DiscountAmount = 0m;
                DiscountPercent = pct;
                if (string.IsNullOrWhiteSpace(DiscountReason))
                    DiscountReason = $"{pct:N0}% Discount (Dr. Reference)";
            }
        });
        FillInitialFullCommand = new RelayCommand(() => InitialPaymentAmount = DraftTotal);
        CreateInvoiceCommand = new AsyncRelayCommand(() => CreateInvoiceAsync(payFullNow: false));
        PayFullAndCreateCommand = new AsyncRelayCommand(() => CreateInvoiceAsync(payFullNow: true));
        FillBalanceCommand = new RelayCommand(() =>
        {
            if (SelectedInvoice is not null)
                PaymentAmount = SelectedInvoice.BalanceDue;
        });
        _recordPaymentCommand = new AsyncRelayCommand(RecordPaymentAsync, () => SelectedInvoice is not null);
        _printBillCommand = new AsyncRelayCommand(PrintBillAsync, () => SelectedInvoice is not null);
        _directPrintBillCommand = new AsyncRelayCommand(DirectPrintBillAsync, () => SelectedInvoice is not null);
        _exportPdfCommand = new AsyncRelayCommand(ExportInvoicePdfAsync, () => SelectedInvoice is not null);
        _copyRepeatBillCommand = new RelayCommand(CopySelectedBillToDraft, () => SelectedInvoice is not null);
        _returnSelectedBillCommand = new AsyncRelayCommand(ReturnSelectedBillFullAsync, () => SelectedInvoice is not null);
        RefreshCommand = new AsyncRelayCommand(InitializeAsync);

        RestoreFromDraftState();
        _ = InitializeAsync();
    }

    public ObservableCollection<Patient> Patients { get; }
    public ObservableCollection<ServiceItem> Services { get; }
    public ObservableCollection<Medicine> Medicines { get; }
    public ObservableCollection<InvoiceItem> LineItems { get; }
    public ObservableCollection<Invoice> Invoices { get; }
    public ObservableCollection<HeldBillDraft> HeldBills { get; }
    public ObservableCollection<SaleReturnLine> ReturnLines { get; }
    public IReadOnlyList<PaymentMethod> PaymentMethods { get; }

    public bool IsAdmin => _session.IsAdmin;
    public bool HasHeldBills => HeldBills.Count > 0;
    public bool HasNoLineItems => LineItems.Count == 0;

    public Patient? SelectedPatient
    {
        get => _selectedPatient;
        set
        {
            if (SetProperty(ref _selectedPatient, value) && value is not null)
            {
                _preselectedPatientId = value.PatientId;
                CustomerName = value.FullName;
                CustomerPhone = value.Phone;
            }
        }
    }

    public string? CustomerName
    {
        get => _customerName;
        set { if (SetProperty(ref _customerName, value)) SaveToDraftState(); }
    }
    public string? CustomerPhone
    {
        get => _customerPhone;
        set { if (SetProperty(ref _customerPhone, value)) SaveToDraftState(); }
    }

    public string? BillSearch
    {
        get => _billSearch;
        set
        {
            if (SetProperty(ref _billSearch, value))
                FilterBills();
        }
    }

    public string? PosScanText
    {
        get => _posScanText;
        set
        {
            if (SetProperty(ref _posScanText, value))
            {
                FilterMedicines();
                OnPropertyChanged(nameof(ShowSearchDropdown));
            }
        }
    }

    public bool ShowSearchDropdown => !string.IsNullOrWhiteSpace(PosScanText) && Medicines.Count > 0;

    public bool UsePrefixSearch
    {
        get => _usePrefixSearch;
        set
        {
            if (SetProperty(ref _usePrefixSearch, value))
                FilterMedicines();
        }
    }

    public bool InStockOnly
    {
        get => _inStockOnly;
        set
        {
            if (SetProperty(ref _inStockOnly, value))
                FilterMedicines();
        }
    }

    public bool IsReturnWithoutReceiptMode
    {
        get => _isReturnWithoutReceiptMode;
        set
        {
            if (SetProperty(ref _isReturnWithoutReceiptMode, value))
                OnPropertyChanged(nameof(PrimaryCheckoutText));
        }
    }

    public string PrimaryCheckoutText
    {
        get
        {
            var hasRet = LineItems.Any(i => i.IsReturnItem);
            var hasNew = LineItems.Any(i => !i.IsReturnItem);
            if (hasRet && hasNew)
            {
                if (ExchangeRefundDue > 0m) return "Complete Exchange & Refund";
                if (DraftTotal == 0m) return "Complete Even Exchange";
                return "Pay Difference & Slip (F12)";
            }
            if (hasRet || IsReturnWithoutReceiptMode)
                return "Process Receipt-less Return";
            return "Pay Full & Slip (F12)";
        }
    }
    public string ReturnReason { get => _returnReason; set => SetProperty(ref _returnReason, value); }

    public ServiceItem? SelectedService { get => _selectedService; set => SetProperty(ref _selectedService, value); }
    public Medicine? SelectedMedicine { get => _selectedMedicine; set => SetProperty(ref _selectedMedicine, value); }
    public int ServiceQuantity { get => _serviceQuantity; set => SetProperty(ref _serviceQuantity, value); }
    public int MedicineQuantity { get => _medicineQuantity; set => SetProperty(ref _medicineQuantity, value); }
    public decimal ConsultationFee { get => _consultationFee; set => SetProperty(ref _consultationFee, value); }
    public string CustomDescription { get => _customDescription; set => SetProperty(ref _customDescription, value); }
    public decimal CustomPrice { get => _customPrice; set => SetProperty(ref _customPrice, value); }
    public int CustomQuantity { get => _customQuantity; set => SetProperty(ref _customQuantity, value); }
    public string? Notes { get => _notes; set => SetProperty(ref _notes, value); }

    public decimal DiscountAmount
    {
        get => _discountAmount;
        set
        {
            if (SetProperty(ref _discountAmount, value))
                NotifyTotalsChanged();
        }
    }

    public decimal DiscountPercent
    {
        get => _discountPercent;
        set
        {
            if (SetProperty(ref _discountPercent, value))
                NotifyTotalsChanged();
        }
    }

    public string? DiscountReason { get => _discountReason; set => SetProperty(ref _discountReason, value); }

    public InvoiceItem? SelectedLineItem
    {
        get => _selectedLineItem;
        set
        {
            if (SetProperty(ref _selectedLineItem, value))
            {
                _applyItemDiscountCommand.NotifyCanExecuteChanged();
                if (value is not null && !_isLoadingLineItem)
                {
                    _isLoadingLineItem = true;
                    try
                    {
                        ItemUnitPrice = value.UnitPrice;
                        ItemDiscountAmount = value.DiscountAmount;
                        ItemDiscountPercent = value.DiscountPercent;
                    }
                    finally
                    {
                        _isLoadingLineItem = false;
                    }
                }
                if (!_isLoadingLineItem)
                    OnPropertyChanged(nameof(HasSelectedLineItem));
                OnPropertyChanged(nameof(SelectedLineItemDiscountInfo));
            }
        }
    }

    public bool HasSelectedLineItem => SelectedLineItem is not null;

    public string SelectedLineItemDiscountInfo
    {
        get
        {
            if (SelectedLineItem is null) return string.Empty;
            var discText = $"Disc: Rs. {SelectedLineItem.EffectiveDiscount:N0} ({SelectedLineItem.DiscountPercent:N0}%)";
            var netText = $"Net: Rs. {SelectedLineItem.LineTotal:N0}";
            if (SelectedLineItem.MedicineId.HasValue &&
                _itemMeta.TryGetValue(SelectedLineItem.MedicineId.Value, out var meta) &&
                meta.MaxDiscountPercent < 100m)
            {
                return $"{discText}  •  Max Allowed: {meta.MaxDiscountPercent:N0}%  •  {netText}";
            }
            return $"{discText}  •  {netText}";
        }
    }
    private decimal _itemUnitPrice;
    private bool _isLoadingLineItem;
    public decimal ItemUnitPrice
    {
        get => _itemUnitPrice;
        set
        {
            if (SetProperty(ref _itemUnitPrice, value) && !_isLoadingLineItem && SelectedLineItem is not null)
                ApplyItemDiscount();
        }
    }
    public decimal ItemDiscountAmount
    {
        get => _itemDiscountAmount;
        set
        {
            if (SetProperty(ref _itemDiscountAmount, value) && !_isLoadingLineItem && SelectedLineItem is not null)
                ApplyItemDiscount();
        }
    }
    public decimal ItemDiscountPercent
    {
        get => _itemDiscountPercent;
        set
        {
            if (SetProperty(ref _itemDiscountPercent, value) && !_isLoadingLineItem && SelectedLineItem is not null)
                ApplyItemDiscount();
        }
    }

    public decimal InitialPaymentAmount
    {
        get => _initialPaymentAmount;
        set
        {
            if (SetProperty(ref _initialPaymentAmount, value))
                OnPropertyChanged(nameof(LiveBalanceText));
        }
    }

    public PaymentMethod InitialPaymentMethod { get => _initialPaymentMethod; set => SetProperty(ref _initialPaymentMethod, value); }
    public decimal PaymentAmount { get => _paymentAmount; set => SetProperty(ref _paymentAmount, value); }
    public PaymentMethod PaymentMethod { get => _paymentMethod; set => SetProperty(ref _paymentMethod, value); }

    public Invoice? SelectedInvoice
    {
        get => _selectedInvoice;
        set
        {
            if (SetProperty(ref _selectedInvoice, value))
            {
                _recordPaymentCommand.NotifyCanExecuteChanged();
                _printBillCommand.NotifyCanExecuteChanged();
                _directPrintBillCommand.NotifyCanExecuteChanged();
                _exportPdfCommand.NotifyCanExecuteChanged();
                _copyRepeatBillCommand.NotifyCanExecuteChanged();
                _returnSelectedBillCommand.NotifyCanExecuteChanged();
                if (value is not null)
                    PaymentAmount = value.BalanceDue;
            }
        }
    }

    public decimal ReturnedTotal => LineItems.Where(i => i.IsReturnItem).Sum(i => i.LineTotal);
    public decimal NewItemsGrossSubtotal => LineItems.Where(i => !i.IsReturnItem).Sum(i => i.GrossTotal);
    public decimal NewItemsNetTotal
    {
        get
        {
            var gross = NewItemsGrossSubtotal;
            var itemDisc = LineItems.Where(i => !i.IsReturnItem).Sum(i => i.EffectiveDiscount);
            var afterItem = Math.Max(0m, gross - itemDisc);
            var billDisc = Math.Max(0m, DiscountAmount) + (afterItem * Math.Clamp(DiscountPercent, 0m, 100m) / 100m);
            return Math.Max(0m, gross - Math.Min(gross, itemDisc + billDisc));
        }
    }

    public decimal DraftSubtotal => NewItemsGrossSubtotal - ReturnedTotal;
    public decimal DraftTotal => Math.Max(0m, NewItemsNetTotal - ReturnedTotal);
    public decimal ExchangeRefundDue => Math.Max(0m, ReturnedTotal - NewItemsNetTotal);

    public decimal DraftCost
    {
        get
        {
            decimal cost = 0m;
            foreach (var item in LineItems.Where(i => !i.IsReturnItem && i.MedicineId.HasValue))
            {
                var med = _allMedicines.FirstOrDefault(m => m.MedicineId == item.MedicineId!.Value);
                if (med is null) continue;
                var unitCost = _itemMeta.TryGetValue(med.MedicineId, out var meta) && meta.AverageCost > 0
                    ? meta.AverageCost
                    : med.PurchasePrice;
                cost += unitCost * item.Quantity;
            }
            return cost;
        }
    }

    public decimal DraftProfit => NewItemsNetTotal - DraftCost;
    public string ProfitMarginText => NewItemsNetTotal > 0
        ? $"Est. Profit: Rs. {DraftProfit:N0} ({(DraftProfit / NewItemsNetTotal * 100m):N1}%)"
        : "Est. Profit: Rs. 0";

    public string LiveBalanceText
    {
        get
        {
            var hasRet = LineItems.Any(i => i.IsReturnItem);
            var hasNew = LineItems.Any(i => !i.IsReturnItem);
            if (hasRet && hasNew)
            {
                if (ExchangeRefundDue > 0m)
                    return $"Return Credit: Rs. {ReturnedTotal:N0}  |  Refund to Patient: Rs. {ExchangeRefundDue:N2}";
                if (InitialPaymentAmount > DraftTotal)
                    return $"Return Credit: Rs. {ReturnedTotal:N0}  |  Change Due: Rs. {InitialPaymentAmount - DraftTotal:N2}";
                return $"Return Credit: Rs. {ReturnedTotal:N0}  |  Difference to Pay: Rs. {Math.Max(0m, DraftTotal - InitialPaymentAmount):N2}";
            }
            if (hasRet)
                return $"Return Refund: Rs. {ReturnedTotal:N2} (Stock will be restored)";

            if (InitialPaymentAmount > DraftTotal)
                return $"Change Due: Rs. {InitialPaymentAmount - DraftTotal:N2}";
            return $"Balance Due: Rs. {Math.Max(0m, DraftTotal - InitialPaymentAmount):N2}";
        }
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public ICommand AddConsultationCommand { get; }
    public ICommand AddServiceCommand { get; }
    public ICommand AddMedicineCommand { get; }
    public ICommand ScanOrSearchMedicineCommand { get; }
    public ICommand SelectSearchMedicineCommand { get; }
    public ICommand DismissSearchDropdownCommand { get; }
    public ICommand SelectNextSearchResultCommand { get; }
    public ICommand SelectPrevSearchResultCommand { get; }
    public ICommand AddCustomItemCommand { get; }
    public ICommand IncrementLineItemCommand { get; }
    public ICommand DecrementLineItemCommand { get; }
    public ICommand ApplyFullPackCommand { get; }
    public ICommand RemoveLineItemCommand { get; }
    public ICommand ClearBillCommand { get; }
    public ICommand HoldCurrentBillCommand { get; }
    public ICommand ResumeHeldBillCommand { get; }
    public ICommand ApplyItemDiscountCommand => _applyItemDiscountCommand;
    public ICommand ApplyFullDiscountCommand { get; }
    public ICommand ApplyPercentPresetCommand { get; }
    public ICommand FillInitialFullCommand { get; }
    public ICommand CreateInvoiceCommand { get; }
    public ICommand PayFullAndCreateCommand { get; }
    public ICommand FillBalanceCommand { get; }
    public ICommand RecordPaymentCommand => _recordPaymentCommand;
    public ICommand PrintBillCommand => _printBillCommand;
    public ICommand DirectPrintBillCommand => _directPrintBillCommand;
    public ICommand ExportPdfCommand => _exportPdfCommand;
    public ICommand CopyRepeatBillCommand => _copyRepeatBillCommand;
    public ICommand ReturnSelectedBillCommand => _returnSelectedBillCommand;
    public ICommand RefreshCommand { get; }

    public void PreselectCustomer(string? customerName, int? patientId = null)
    {
        CustomerName = customerName;
        _preselectedPatientId = patientId;
    }

    private void NotifyTotalsChanged()
    {
        OnPropertyChanged(nameof(DraftSubtotal));
        OnPropertyChanged(nameof(DraftTotal));
        OnPropertyChanged(nameof(LiveBalanceText));
        OnPropertyChanged(nameof(ProfitMarginText));
        OnPropertyChanged(nameof(HasNoLineItems));
        OnPropertyChanged(nameof(PrimaryCheckoutText));
        SaveToDraftState();
    }

    private void SaveToDraftState()
    {
        if (_isRestoringDraft) return;
        _draftState.LineItems.Clear();
        _draftState.LineItems.AddRange(LineItems);
        _draftState.HeldBills.Clear();
        _draftState.HeldBills.AddRange(HeldBills);
        _draftState.HoldCounter = _holdCounter;
        _draftState.PreselectedPatientId = _preselectedPatientId;
        _draftState.CustomerName = _customerName;
        _draftState.CustomerPhone = _customerPhone;
        _draftState.Notes = _notes;
        _draftState.DiscountAmount = _discountAmount;
        _draftState.DiscountPercent = _discountPercent;
        _draftState.DiscountReason = _discountReason;
        _draftState.InitialPaymentAmount = _initialPaymentAmount;
        _draftState.InitialPaymentMethod = _initialPaymentMethod;
        _draftState.IsReturnWithoutReceiptMode = _isReturnWithoutReceiptMode;
        _draftState.ReturnReason = _returnReason;
    }

    private void RestoreFromDraftState()
    {
        _isRestoringDraft = true;
        try
        {
            LineItems.Clear();
            foreach (var item in _draftState.LineItems)
                LineItems.Add(item);

            HeldBills.Clear();
            foreach (var held in _draftState.HeldBills)
                HeldBills.Add(held);

            _holdCounter = _draftState.HoldCounter;
            _preselectedPatientId = _draftState.PreselectedPatientId;
            _customerName = _draftState.CustomerName;
            _customerPhone = _draftState.CustomerPhone;
            _notes = _draftState.Notes;
            _discountAmount = _draftState.DiscountAmount;
            _discountPercent = _draftState.DiscountPercent;
            _discountReason = _draftState.DiscountReason;
            _initialPaymentAmount = _draftState.InitialPaymentAmount;
            _initialPaymentMethod = _draftState.InitialPaymentMethod;
            _isReturnWithoutReceiptMode = _draftState.IsReturnWithoutReceiptMode;
            _returnReason = _draftState.ReturnReason;

            OnPropertyChanged(nameof(CustomerName));
            OnPropertyChanged(nameof(CustomerPhone));
            OnPropertyChanged(nameof(Notes));
            OnPropertyChanged(nameof(DiscountAmount));
            OnPropertyChanged(nameof(DiscountPercent));
            OnPropertyChanged(nameof(DiscountReason));
            OnPropertyChanged(nameof(InitialPaymentAmount));
            OnPropertyChanged(nameof(InitialPaymentMethod));
            OnPropertyChanged(nameof(IsReturnWithoutReceiptMode));
            OnPropertyChanged(nameof(ReturnReason));
            OnPropertyChanged(nameof(HasHeldBills));
            OnPropertyChanged(nameof(HasNoLineItems));
            OnPropertyChanged(nameof(DraftSubtotal));
            OnPropertyChanged(nameof(DraftTotal));
            OnPropertyChanged(nameof(LiveBalanceText));
            OnPropertyChanged(nameof(ProfitMarginText));
            OnPropertyChanged(nameof(PrimaryCheckoutText));
        }
        finally
        {
            _isRestoringDraft = false;
        }
    }

    private async Task InitializeAsync()
    {
        if (!await _loadLock.WaitAsync(0)) return;
        try
        {
            _settings = _posStore.GetSettings();
            _itemMeta = _posStore.GetAllItemMetadata();

            var services = await _billingService.GetActiveServicesAsync();
            var medicines = (await _inventoryService.GetMedicinesAsync()).ToList();
            var patients = await _patientService.SearchAsync(string.Empty, includeInactive: false);
            var recent = (await _billingService.GetRecentInvoicesAsync(100)).ToList();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _usePrefixSearch = _settings.SearchMatchMode == SearchMatchMode.Prefix;
                _inStockOnly = _settings.ShowOnlyInStockInPos;
                OnPropertyChanged(nameof(UsePrefixSearch));
                OnPropertyChanged(nameof(InStockOnly));

                Patients.Clear();
                foreach (var pt in patients) Patients.Add(pt);

                Services.Clear();
                foreach (var s in services) Services.Add(s);
                SelectedService = Services.FirstOrDefault();

                _allMedicines = medicines;
                FilterMedicines();

                _allRecentInvoices = recent;
                FilterBills();
            });
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private void MoveSearchSelection(int delta)
    {
        if (Medicines.Count == 0) return;
        var idx = SelectedMedicine is null ? -1 : Medicines.IndexOf(SelectedMedicine);
        var next = Math.Clamp(idx + delta, 0, Medicines.Count - 1);
        SelectedMedicine = Medicines[next];
    }

    private void FilterMedicines()
    {
        var prevId = SelectedMedicine?.MedicineId;
        Medicines.Clear();
        var q = PosScanText?.Trim();

        IEnumerable<Medicine> source = _allMedicines;
        if (InStockOnly)
            source = source.Where(m => m.CurrentStock > 0);

        var cmp = StringComparison.OrdinalIgnoreCase;
        var matches = string.IsNullOrWhiteSpace(q)
            ? source
            : source.Where(m => UsePrefixSearch
                ? m.Name.StartsWith(q, cmp) ||
                  (!string.IsNullOrWhiteSpace(m.GenericName) && m.GenericName.StartsWith(q, cmp)) ||
                  (!string.IsNullOrWhiteSpace(m.Company) && m.Company.StartsWith(q, cmp)) ||
                  (!string.IsNullOrWhiteSpace(m.Category) && m.Category.StartsWith(q, cmp)) ||
                  (!string.IsNullOrWhiteSpace(m.Barcode) && m.Barcode.StartsWith(q, cmp))
                : m.Name.Contains(q, cmp) ||
                  (!string.IsNullOrWhiteSpace(m.Barcode) && m.Barcode.Contains(q, cmp)) ||
                  (!string.IsNullOrWhiteSpace(m.GenericName) && m.GenericName.Contains(q, cmp)) ||
                  (!string.IsNullOrWhiteSpace(m.Category) && m.Category.Contains(q, cmp)) ||
                  (!string.IsNullOrWhiteSpace(m.Company) && m.Company.Contains(q, cmp)));

        foreach (var m in matches)
            Medicines.Add(m);

        SelectedMedicine = Medicines.FirstOrDefault(m => m.MedicineId == prevId) ?? Medicines.FirstOrDefault();
        OnPropertyChanged(nameof(ShowSearchDropdown));
    }

    public async Task<bool> TryScanBarcodeAsync(string? raw)
    {
        var query = raw?.Trim();
        if (string.IsNullOrWhiteSpace(query)) return false;

        var match = _allMedicines.FirstOrDefault(m =>
            !string.IsNullOrWhiteSpace(m.Barcode) &&
            m.Barcode.Equals(query, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            match = await _inventoryService.GetMedicineByBarcodeAsync(query);
            if (match is not null && _allMedicines.All(m => m.MedicineId != match.MedicineId))
                _allMedicines.Add(match);
        }

        if (match is null) return false;

        AddOrIncrementMedicine(match, 1);
        PosScanText = string.Empty;
        StatusMessage = IsReturnWithoutReceiptMode
            ? $"Scanned for return: {match.Name}"
            : $"Scanned & added: {match.Name} (Rs. {match.SellingPrice:N0})";
        return true;
    }

    private void ScanOrSearchMedicine()
    {
        var query = PosScanText?.Trim();
        Medicine? target = null;

        if (!string.IsNullOrWhiteSpace(query))
        {
            target = _allMedicines.FirstOrDefault(m =>
                !string.IsNullOrWhiteSpace(m.Barcode) &&
                m.Barcode.Equals(query, StringComparison.OrdinalIgnoreCase));
        }

        target ??= SelectedMedicine ?? (Medicines.Count == 1 ? Medicines[0] : null);

        if (target is null)
        {
            StatusMessage = Medicines.Count > 0
                ? $"Found {Medicines.Count} matches — use Up/Down arrows and Enter."
                : $"No medicine found for '{query}'.";
            return;
        }

        AddOrIncrementMedicine(target, 1);
        PosScanText = string.Empty;
    }

    private void AddOrIncrementMedicine(Medicine target, int qtyToAdd)
    {
        var isReturn = IsReturnWithoutReceiptMode;
        var existing = LineItems.FirstOrDefault(i => i.MedicineId == target.MedicineId && i.IsReturnItem == isReturn);
        var nextQty = (existing?.Quantity ?? 0) + qtyToAdd;

        if (!isReturn && target.CurrentStock < nextQty)
        {
            StatusMessage = $"Insufficient stock for {target.Name} (Available: {target.CurrentStock}).";
            return;
        }

        if (existing is not null)
        {
            existing.Quantity = nextQty;
            var idx = LineItems.IndexOf(existing);
            if (idx >= 0) LineItems[idx] = existing;
            SelectedLineItem = existing;
        }
        else
        {
            var item = new InvoiceItem
            {
                ItemType = BillItemType.Medicine,
                MedicineId = target.MedicineId,
                Description = target.Name,
                Quantity = qtyToAdd,
                UnitPrice = target.SellingPrice,
                IsReturnItem = isReturn
            };
            LineItems.Add(item);
            SelectedLineItem = item;
        }

        var packSize = _itemMeta.TryGetValue(target.MedicineId, out var meta) ? meta.PackSize : 1;
        var remaining = target.CurrentStock - nextQty;
        var packInfo = packSize > 1 ? $" | Pack={packSize}" : string.Empty;
        StatusMessage = isReturn
            ? $"Added [RETURN] {target.Name} (Rs. {target.SellingPrice:N0} credit). Uncheck Return / Exchange Mode to add replacement medicine."
            : (!isReturn && remaining <= target.MinStockLevel
                ? $"Added {target.Name} (Low stock: {remaining} left{packInfo})."
                : $"Added {target.Name} (Rs. {target.SellingPrice:N0}{packInfo}).");

        NotifyTotalsChanged();
    }

    private void ApplyFullPackToSelectedOrLast()
    {
        var targetItem = SelectedLineItem ?? LineItems.LastOrDefault(i => i.MedicineId.HasValue);
        if (targetItem?.MedicineId is null) return;

        var med = _allMedicines.FirstOrDefault(m => m.MedicineId == targetItem.MedicineId.Value);
        if (med is null) return;

        var packSize = _itemMeta.TryGetValue(med.MedicineId, out var meta) ? Math.Max(1, meta.PackSize) : 1;
        if (!IsReturnWithoutReceiptMode && med.CurrentStock < packSize)
        {
            StatusMessage = $"Insufficient stock for full pack ({packSize} needed, {med.CurrentStock} available).";
            return;
        }

        targetItem.Quantity = packSize;
        var idx = LineItems.IndexOf(targetItem);
        if (idx >= 0) LineItems[idx] = targetItem;
        StatusMessage = $"Set {med.Name} quantity to 1 full pack ({packSize} units).";
        NotifyTotalsChanged();
    }

    private void HoldCurrentBill()
    {
        if (LineItems.Count == 0)
        {
            StatusMessage = "Add items before holding a bill.";
            return;
        }

        var title = string.IsNullOrWhiteSpace(CustomerName)
            ? $"Hold #{_holdCounter++} ({LineItems.Count})"
            : $"{CustomerName.Trim()} ({LineItems.Count})";

        HeldBills.Add(new HeldBillDraft
        {
            Title = title,
            PatientId = _preselectedPatientId,
            CustomerName = CustomerName,
            CustomerPhone = CustomerPhone,
            Notes = Notes,
            DiscountAmount = DiscountAmount,
            DiscountPercent = DiscountPercent,
            DiscountReason = DiscountReason,
            Items = LineItems.Select(i => new InvoiceItem
            {
                ItemType = i.ItemType,
                ServiceId = i.ServiceId,
                MedicineId = i.MedicineId,
                Description = i.Description,
                Quantity = i.Quantity,
                UnitPrice = i.UnitPrice,
                DiscountAmount = i.DiscountAmount,
                DiscountPercent = i.DiscountPercent
            }).ToList()
        });

        OnPropertyChanged(nameof(HasHeldBills));
        ClearDraft();
        StatusMessage = $"Bill held as '{title}'.";
    }

    private void ResumeHeldBill(HeldBillDraft? draft)
    {
        if (draft is null) return;
        if (LineItems.Count > 0)
            HoldCurrentBill();

        HeldBills.Remove(draft);
        OnPropertyChanged(nameof(HasHeldBills));

        _preselectedPatientId = draft.PatientId;
        CustomerName = draft.CustomerName;
        CustomerPhone = draft.CustomerPhone;
        Notes = draft.Notes;
        DiscountAmount = draft.DiscountAmount;
        DiscountPercent = draft.DiscountPercent;
        DiscountReason = draft.DiscountReason;
        LineItems.Clear();
        foreach (var item in draft.Items)
            LineItems.Add(item);

        NotifyTotalsChanged();
        StatusMessage = $"Resumed held bill '{draft.Title}'.";
    }

    private async Task LoadRecentInvoicesAsync()
    {
        _allRecentInvoices = (await _billingService.GetRecentInvoicesAsync(100)).ToList();
        await Dispatcher.UIThread.InvokeAsync(FilterBills);
    }

    private void FilterBills()
    {
        var prevId = SelectedInvoice?.InvoiceId;
        Invoices.Clear();
        var q = BillSearch?.Trim();
        var matches = string.IsNullOrWhiteSpace(q)
            ? _allRecentInvoices
            : _allRecentInvoices.Where(i =>
                i.BillNumber.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.DisplayCustomerName.Contains(q, StringComparison.OrdinalIgnoreCase));

        foreach (var inv in matches)
            Invoices.Add(inv);

        SelectedInvoice = Invoices.FirstOrDefault(i => i.InvoiceId == prevId) ?? Invoices.FirstOrDefault();
    }

    private void AddConsultation()
    {
        if (ConsultationFee < 0) return;
        LineItems.Add(new InvoiceItem
        {
            ItemType = BillItemType.Consultation,
            Description = "Doctor Consultation Fee",
            Quantity = 1,
            UnitPrice = ConsultationFee
        });
        NotifyTotalsChanged();
    }

    private void AddService()
    {
        if (SelectedService is null || ServiceQuantity <= 0) return;
        LineItems.Add(new InvoiceItem
        {
            ItemType = BillItemType.Service,
            ServiceId = SelectedService.ServiceId,
            Description = SelectedService.ServiceName,
            Quantity = ServiceQuantity,
            UnitPrice = SelectedService.DefaultPrice
        });
        NotifyTotalsChanged();
    }

    private void AddMedicine()
    {
        if (SelectedMedicine is null || MedicineQuantity <= 0) return;
        AddOrIncrementMedicine(SelectedMedicine, MedicineQuantity);
    }

    private void AddCustomItem()
    {
        if (string.IsNullOrWhiteSpace(CustomDescription) || CustomQuantity <= 0 || CustomPrice < 0)
        {
            StatusMessage = "Enter a valid custom item description, quantity, and price.";
            return;
        }

        LineItems.Add(new InvoiceItem
        {
            ItemType = BillItemType.Custom,
            Description = CustomDescription.Trim(),
            Quantity = CustomQuantity,
            UnitPrice = CustomPrice
        });
        CustomDescription = string.Empty;
        CustomPrice = 0m;
        CustomQuantity = 1;
        StatusMessage = null;
        NotifyTotalsChanged();
    }

    private void IncrementLineItem(InvoiceItem? item)
    {
        if (item is null) return;
        if (!item.IsReturnItem && item.MedicineId.HasValue)
        {
            var med = _allMedicines.FirstOrDefault(m => m.MedicineId == item.MedicineId.Value);
            if (med is not null && med.CurrentStock < item.Quantity + 1)
            {
                StatusMessage = $"Insufficient stock for {med.Name} (Available: {med.CurrentStock}).";
                return;
            }
        }

        item.Quantity += 1;
        var idx = LineItems.IndexOf(item);
        if (idx >= 0) LineItems[idx] = item;
        NotifyTotalsChanged();
    }

    private void DecrementLineItem(InvoiceItem? item)
    {
        if (item is null) return;
        if (item.Quantity <= 1)
        {
            RemoveLineItem(item);
            return;
        }

        item.Quantity -= 1;
        var idx = LineItems.IndexOf(item);
        if (idx >= 0) LineItems[idx] = item;
        NotifyTotalsChanged();
    }

    private void RemoveLineItem(InvoiceItem? item)
    {
        if (item is not null && LineItems.Remove(item))
            NotifyTotalsChanged();
    }

    private void ApplyItemDiscount()
    {
        if (SelectedLineItem is null) return;
        var requestedAmt = Math.Max(0m, ItemDiscountAmount);
        var requestedPct = Math.Clamp(ItemDiscountPercent, 0m, 100m);

        if (SelectedLineItem.MedicineId.HasValue && _itemMeta.TryGetValue(SelectedLineItem.MedicineId.Value, out var meta))
        {
            var effectivePct = SelectedLineItem.GrossTotal > 0
                ? ((requestedAmt + (SelectedLineItem.GrossTotal * requestedPct / 100m)) / SelectedLineItem.GrossTotal) * 100m
                : 0m;
            if (effectivePct > meta.MaxDiscountPercent)
            {
                StatusMessage = $"Discount exceeds max allowed ({meta.MaxDiscountPercent:N0}%) for {SelectedLineItem.Description}.";
                return;
            }
        }

        var updated = new InvoiceItem
        {
            InvoiceId = SelectedLineItem.InvoiceId,
            ItemType = SelectedLineItem.ItemType,
            MedicineId = SelectedLineItem.MedicineId,
            ServiceId = SelectedLineItem.ServiceId,
            Description = SelectedLineItem.Description,
            Quantity = SelectedLineItem.Quantity,
            UnitPrice = Math.Max(0m, ItemUnitPrice),
            DiscountAmount = requestedAmt,
            DiscountPercent = requestedPct
        };

        var idx = LineItems.IndexOf(SelectedLineItem);
        if (idx >= 0)
        {
            _isLoadingLineItem = true;
            try
            {
                LineItems.RemoveAt(idx);
                LineItems.Insert(idx, updated);
                SelectedLineItem = updated;
            }
            finally
            {
                _isLoadingLineItem = false;
            }
        }

        NotifyTotalsChanged();
        StatusMessage = $"Updated '{updated.Description}': Rate Rs. {updated.UnitPrice:N0}, Disc Rs. {updated.EffectiveDiscount:N0}.";
    }

    public async Task<List<MedicineSearchDetailRow>> BuildMedicineSearchRowsAsync(string? initialFilter = null)
    {
        var batches = await _inventoryService.GetExpiringBatchesAsync(3650);
        var batchByMed = batches
            .GroupBy(b => b.MedicineId)
            .ToDictionary(g => g.Key, g => g.OrderBy(b => b.ExpiryDate).First());

        var rows = new List<MedicineSearchDetailRow>();
        foreach (var m in _allMedicines)
        {
            var meta = _itemMeta.TryGetValue(m.MedicineId, out var foundMeta) ? foundMeta : new ItemMetadata();
            batchByMed.TryGetValue(m.MedicineId, out var batch);
            rows.Add(new MedicineSearchDetailRow
            {
                Medicine = m,
                Name = m.Name,
                GenericName = m.GenericName ?? string.Empty,
                Category = m.Category,
                Company = m.Company ?? string.Empty,
                PackSize = meta.PackSize,
                CurrentStock = m.CurrentStock,
                SellingPrice = m.SellingPrice,
                BatchNumber = batch?.BatchNumber ?? "-",
                ExpiryText = batch is not null ? batch.ExpiryDate.ToString("dd/MM/yyyy") : "-",
                RackLocation = meta.RackLocation
            });
        }
        return rows;
    }

    public IReadOnlyList<Invoice> AllLoadedInvoices => _allRecentInvoices;
    public Task RefreshBillsAsync() => InitializeAsync();

    private void ClearDraft()
    {
        LineItems.Clear();
        SelectedPatient = null;
        CustomerName = string.Empty;
        CustomerPhone = string.Empty;
        _preselectedPatientId = null;
        Notes = string.Empty;
        DiscountAmount = 0m;
        DiscountPercent = 0m;
        DiscountReason = string.Empty;
        InitialPaymentAmount = 0m;
        StatusMessage = null;
        _draftState.ClearActiveDraft();
        NotifyTotalsChanged();
    }

    private async Task CreateInvoiceAsync(bool payFullNow)
    {
        try
        {
            if (LineItems.Count == 0)
            {
                StatusMessage = "Add at least one item before saving.";
                return;
            }

            var returnItems = LineItems.Where(i => i.IsReturnItem).ToList();
            var newItems = LineItems.Where(i => !i.IsReturnItem).ToList();

            // Pure return (no replacement/new items)
            if (newItems.Count == 0 && (returnItems.Count > 0 || IsReturnWithoutReceiptMode))
            {
                var retSource = returnItems.Count > 0 ? returnItems : LineItems.ToList();
                var retLines = retSource
                    .Where(i => i.MedicineId.HasValue)
                    .Select(i => new SaleReturnLine
                    {
                        MedicineId = i.MedicineId!.Value,
                        Description = i.Description,
                        SoldQuantity = i.Quantity,
                        ReturnQuantity = i.Quantity,
                        UnitPrice = i.UnitPrice
                    })
                    .ToList();

                if (retLines.Count == 0)
                {
                    StatusMessage = "Return requires at least one medicine item.";
                    return;
                }

                var retRes = await _posStore.ProcessSaleReturnAsync(
                    _db,
                    null,
                    string.Empty,
                    isReceiptless: true,
                    retLines,
                    string.IsNullOrWhiteSpace(ReturnReason) ? "Walk-in return without receipt" : ReturnReason,
                    _session.CurrentUser?.UserId ?? 0);

                if (!retRes.Success)
                {
                    StatusMessage = retRes.ErrorMessage;
                    return;
                }

                _allMedicines = (await _inventoryService.GetMedicinesAsync()).ToList();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    ClearDraft();
                    IsReturnWithoutReceiptMode = false;
                    ReturnReason = string.Empty;
                    FilterMedicines();
                    StatusMessage = $"Return {retRes.Data} processed and stock restored.";
                });
                return;
            }

            // Below-cost guardrail check (against new items)
            if (!_settings.AllowBelowCostSale && NewItemsNetTotal < DraftCost)
            {
                StatusMessage = $"Blocked: Net Total (Rs. {NewItemsNetTotal:N0}) is below cost (Rs. {DraftCost:N0}). Enable 'Allow Below-Cost Sale' in Settings to override.";
                return;
            }

            // If mixed exchange: validate stock for new medicine items first
            foreach (var grp in newItems.Where(i => i.MedicineId.HasValue).GroupBy(i => i.MedicineId!.Value))
            {
                var med = _allMedicines.FirstOrDefault(m => m.MedicineId == grp.Key);
                var req = grp.Sum(i => i.Quantity);
                if (med is not null && med.CurrentStock < req)
                {
                    StatusMessage = $"Insufficient stock for replacement {med.Name} (Available: {med.CurrentStock}, Requested: {req}).";
                    return;
                }
            }

            string? exchangeReturnNo = null;
            var exchangeCredit = 0m;
            var exchangeRefundDue = ExchangeRefundDue;
            if (returnItems.Count > 0)
            {
                var retLines = returnItems
                    .Where(i => i.MedicineId.HasValue)
                    .Select(i => new SaleReturnLine
                    {
                        MedicineId = i.MedicineId!.Value,
                        Description = i.Description,
                        SoldQuantity = i.Quantity,
                        ReturnQuantity = i.Quantity,
                        UnitPrice = i.UnitPrice
                    })
                    .ToList();

                if (retLines.Count > 0)
                {
                    var retRes = await _posStore.ProcessSaleReturnAsync(
                        _db,
                        null,
                        string.Empty,
                        isReceiptless: true,
                        retLines,
                        string.IsNullOrWhiteSpace(ReturnReason) ? "Medicine exchange / adjustment" : ReturnReason,
                        _session.CurrentUser?.UserId ?? 0);

                    if (!retRes.Success)
                    {
                        StatusMessage = retRes.ErrorMessage;
                        return;
                    }
                    exchangeReturnNo = retRes.Data;
                    exchangeCredit = Math.Min(NewItemsNetTotal, ReturnedTotal);
                }
            }

            if (payFullNow)
                InitialPaymentAmount = DraftTotal;

            var cashTendered = InitialPaymentAmount;
            var paymentToRecord = Math.Min(cashTendered, DraftTotal);
            var phone = CustomerPhone?.Trim();

            var effectiveDiscountAmount = DiscountAmount + exchangeCredit;
            var effectiveDiscountReason = exchangeReturnNo is not null
                ? string.IsNullOrWhiteSpace(DiscountReason)
                    ? $"Exchange Credit: Rs. {ReturnedTotal:N0} ({exchangeReturnNo})"
                    : $"{DiscountReason.Trim()} | Exchange Credit: Rs. {ReturnedTotal:N0} ({exchangeReturnNo})"
                : DiscountReason;
            var effectiveNotes = exchangeReturnNo is not null
                ? (exchangeRefundDue > 0m
                    ? $"Exchange ({exchangeReturnNo}) — Refund due to patient: Rs. {exchangeRefundDue:N2}. {Notes}".Trim()
                    : $"Exchange ({exchangeReturnNo}) — Difference billed. {Notes}".Trim())
                : Notes;

            var result = await _billingService.CreateInvoiceAsync(
                _preselectedPatientId,
                null,
                newItems,
                effectiveNotes,
                paymentToRecord,
                InitialPaymentMethod,
                effectiveDiscountAmount,
                DiscountPercent,
                effectiveDiscountReason,
                CustomerName);

            if (!result.Success || result.Data is null)
            {
                await Dispatcher.UIThread.InvokeAsync(() => StatusMessage = result.ErrorMessage);
                return;
            }

            var uid = _session.CurrentUser?.UserId ?? 0;
            var soldMedLines = newItems
                .Where(i => i.MedicineId.HasValue)
                .Select(i =>
                {
                    var med = _allMedicines.FirstOrDefault(m => m.MedicineId == i.MedicineId!.Value);
                    var cost = _itemMeta.TryGetValue(i.MedicineId!.Value, out var mMeta) && mMeta.AverageCost > 0
                        ? mMeta.AverageCost
                        : (med?.PurchasePrice ?? 0m);
                    return (i.MedicineId!.Value, i.Description, i.Quantity, cost);
                })
                .ToList();
            if (soldMedLines.Count > 0)
                _posStore.LogSaleMovements(result.Data.BillNumber, soldMedLines, "Sale", uid);

            var billedServices = newItems
                .Where(i => i.ServiceId.HasValue)
                .Select(i => (i.ServiceId!.Value, i.Description, i.Quantity))
                .ToList();
            if (billedServices.Count > 0)
                await _posStore.DeductProcedureConsumablesAsync(_inventoryService, billedServices, result.Data.BillNumber, uid);

            _lastCashTendered = cashTendered;
            _lastCustomerPhone = phone;
            CloudSyncClient.NotifyDataChanged("invoice-created");
            _allMedicines = (await _inventoryService.GetMedicinesAsync()).ToList();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                ClearDraft();
                IsReturnWithoutReceiptMode = false;
                ReturnReason = string.Empty;
                StatusMessage = exchangeReturnNo is not null
                    ? (exchangeRefundDue > 0m
                        ? $"Exchange {result.Data.BillNumber} ({exchangeReturnNo}) complete. Stock updated for both. Refund Rs. {exchangeRefundDue:N2} to patient."
                        : $"Exchange {result.Data.BillNumber} ({exchangeReturnNo}) complete. Stock updated for both. Difference: Rs. {result.Data.TotalAmount:N2}.")
                    : $"Bill {result.Data.BillNumber} created ({result.Data.Status}).";
                FilterMedicines();
            });

            await LoadRecentInvoicesAsync();
            await Dispatcher.UIThread.InvokeAsync(() =>
                SelectedInvoice = Invoices.FirstOrDefault(i => i.InvoiceId == result.Data.InvoiceId));

            var clinic = await _billingService.GetClinicProfileAsync();
            var slipInvoice = SelectedInvoice ?? result.Data;
            await ReceiptPrintHelper.ShowBillSlipAsync(
                slipInvoice,
                clinic,
                _session.CurrentUser?.FullName,
                phone,
                cashTendered,
                _fileDialogService);
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() => StatusMessage = $"Could not create bill: {ex.Message}");
        }
    }

    private void CopySelectedBillToDraft()
    {
        if (SelectedInvoice is null) return;
        ClearDraft();
        _preselectedPatientId = SelectedInvoice.PatientId;
        CustomerName = SelectedInvoice.CustomerName ?? SelectedInvoice.Patient?.FullName;
        CustomerPhone = SelectedInvoice.Patient?.Phone;
        Notes = $"Repeat of {SelectedInvoice.BillNumber}";

        foreach (var item in SelectedInvoice.Items)
        {
            LineItems.Add(new InvoiceItem
            {
                ItemType = item.ItemType,
                ServiceId = item.ServiceId,
                MedicineId = item.MedicineId,
                Description = item.Description,
                Quantity = item.Quantity,
                UnitPrice = item.UnitPrice
            });
        }

        NotifyTotalsChanged();
        StatusMessage = $"Cloned items from {SelectedInvoice.BillNumber} into new draft.";
    }

    private async Task ReturnSelectedBillFullAsync()
    {
        if (SelectedInvoice is null) return;
        try
        {
            if (SelectedInvoice.Status == InvoiceStatus.Void)
            {
                StatusMessage = $"Bill {SelectedInvoice.BillNumber} is already returned/voided.";
                return;
            }

            var reason = string.IsNullOrWhiteSpace(ReturnReason) ? "Returned by customer" : ReturnReason.Trim();
            var retLines = SelectedInvoice.Items
                .Where(i => i.MedicineId.HasValue)
                .Select(i => new SaleReturnLine
                {
                    MedicineId = i.MedicineId!.Value,
                    Description = i.Description,
                    SoldQuantity = i.Quantity,
                    ReturnQuantity = i.Quantity,
                    UnitPrice = i.UnitPrice
                })
                .ToList();

            string returnRef = "VOID";
            if (retLines.Count > 0)
            {
                var res = await _posStore.ProcessSaleReturnAsync(
                    _db,
                    SelectedInvoice.InvoiceId,
                    SelectedInvoice.BillNumber,
                    isReceiptless: false,
                    retLines,
                    reason,
                    _session.CurrentUser?.UserId ?? 0);

                if (!res.Success)
                {
                    StatusMessage = res.ErrorMessage;
                    return;
                }
                returnRef = res.Data ?? "RET";
            }

            var dbInv = await _db.Invoices.FindAsync(SelectedInvoice.InvoiceId);
            if (dbInv is not null)
            {
                dbInv.Status = InvoiceStatus.Void;
                dbInv.Notes = string.IsNullOrWhiteSpace(dbInv.Notes)
                    ? $"RETURNED ({returnRef}): {reason}"
                    : $"{dbInv.Notes} | RETURNED ({returnRef}): {reason}";
                await _db.SaveChangesAsync();
            }

            await InitializeAsync();
            StatusMessage = $"Bill {SelectedInvoice?.BillNumber} marked RETURNED ({returnRef}) and stock restored.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not process return: {ex.Message}";
        }
    }

    private async Task RecordPaymentAsync()
    {
        if (SelectedInvoice is null) return;
        try
        {
            var targetId = SelectedInvoice.InvoiceId;
            var billNumber = SelectedInvoice.BillNumber;
            var result = await _billingService.RecordPaymentAsync(targetId, PaymentAmount, PaymentMethod);
            if (result.Success)
                CloudSyncClient.NotifyDataChanged("payment-recorded");
            await Dispatcher.UIThread.InvokeAsync(() =>
                StatusMessage = result.Success ? $"Payment recorded on {billNumber}." : result.ErrorMessage);
            await LoadRecentInvoicesAsync();
            await Dispatcher.UIThread.InvokeAsync(() =>
                SelectedInvoice = Invoices.FirstOrDefault(i => i.InvoiceId == targetId));
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() => StatusMessage = $"Could not record payment: {ex.Message}");
        }
    }

    private async Task PrintBillAsync()
    {
        if (SelectedInvoice is null) return;
        try
        {
            var clinic = await _billingService.GetClinicProfileAsync();
            await ReceiptPrintHelper.ShowBillSlipAsync(
                SelectedInvoice,
                clinic,
                _session.CurrentUser?.FullName,
                _lastCustomerPhone,
                _lastCashTendered,
                _fileDialogService);
            StatusMessage = $"Displayed Sales Slip for {SelectedInvoice.BillNumber}.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not display Sales Slip: {ex.Message}";
        }
    }

    private async Task DirectPrintBillAsync()
    {
        if (SelectedInvoice is null) return;
        try
        {
            var clinic = await _billingService.GetClinicProfileAsync();
            ReceiptPrintHelper.PrintSalesSlipToOs(
                SelectedInvoice,
                clinic,
                _session.CurrentUser?.FullName,
                _lastCustomerPhone,
                _lastCashTendered);
            StatusMessage = $"Opened printable Sales Slip for {SelectedInvoice.BillNumber}.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not print Sales Slip: {ex.Message}";
        }
    }

    private async Task ExportInvoicePdfAsync()
    {
        if (SelectedInvoice is null) return;
        try
        {
            var billLabel = string.IsNullOrWhiteSpace(SelectedInvoice.BillNumber)
                ? $"Invoice_{SelectedInvoice.InvoiceId}"
                : SelectedInvoice.BillNumber;

            var path = await _fileDialogService.SaveFileAsync(
                "Save Sales Slip PDF",
                $"{billLabel}.pdf",
                "pdf",
                "PDF Files",
                "pdf");

            if (string.IsNullOrWhiteSpace(path)) return;

            var clinic = await _billingService.GetClinicProfileAsync();
            SalesSlipPdfExporter.ExportSalesSlip(
                SelectedInvoice,
                clinic,
                path,
                _session.CurrentUser?.FullName,
                _lastCustomerPhone,
                _lastCashTendered,
                _settings);
            StatusMessage = $"Sales Slip exported to {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not export PDF: {ex.Message}";
        }
    }
}
