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
using DermaCare.Reports;

namespace DermaCare.Avalonia.ViewModels.Billing;

public class InvoiceViewModel : ViewModelBase
{
    private readonly IBillingService _billingService;
    private readonly IInventoryService _inventoryService;
    private readonly IFileDialogService _fileDialogService;
    private readonly PdfReportExporter _pdfExporter;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private List<Invoice> _allRecentInvoices = new();
    private List<Medicine> _allMedicines = new();
    private string? _customerName;
    private string? _billSearch;
    private string? _posScanText;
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

    private readonly RelayCommand _applyItemDiscountCommand;
    private readonly AsyncRelayCommand _recordPaymentCommand;
    private readonly AsyncRelayCommand _printBillCommand;
    private readonly AsyncRelayCommand _exportPdfCommand;

    public InvoiceViewModel(
        IBillingService billingService,
        IInventoryService inventoryService,
        IFileDialogService fileDialogService,
        PdfReportExporter pdfExporter)
    {
        _billingService = billingService;
        _inventoryService = inventoryService;
        _fileDialogService = fileDialogService;
        _pdfExporter = pdfExporter;

        Services = new ObservableCollection<ServiceItem>();
        Medicines = new ObservableCollection<Medicine>();
        LineItems = new ObservableCollection<InvoiceItem>();
        Invoices = new ObservableCollection<Invoice>();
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
        AddCustomItemCommand = new RelayCommand(AddCustomItem);
        RemoveLineItemCommand = new RelayCommand<InvoiceItem?>(RemoveLineItem);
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
        CreateInvoiceCommand = new AsyncRelayCommand(CreateInvoiceAsync);
        FillBalanceCommand = new RelayCommand(() =>
        {
            if (SelectedInvoice is not null)
                PaymentAmount = SelectedInvoice.BalanceDue;
        });
        _recordPaymentCommand = new AsyncRelayCommand(RecordPaymentAsync, () => SelectedInvoice is not null);
        _printBillCommand = new AsyncRelayCommand(PrintBillAsync, () => SelectedInvoice is not null);
        _exportPdfCommand = new AsyncRelayCommand(ExportInvoicePdfAsync, () => SelectedInvoice is not null);
        RefreshCommand = new AsyncRelayCommand(InitializeAsync);

        _ = InitializeAsync();
    }

    public ObservableCollection<ServiceItem> Services { get; }
    public ObservableCollection<Medicine> Medicines { get; }
    public ObservableCollection<InvoiceItem> LineItems { get; }
    public ObservableCollection<Invoice> Invoices { get; }
    public IReadOnlyList<PaymentMethod> PaymentMethods { get; }

    public string? CustomerName { get => _customerName; set => SetProperty(ref _customerName, value); }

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
                FilterMedicines();
        }
    }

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
                OnPropertyChanged(nameof(DraftTotal));
        }
    }

    public decimal DiscountPercent
    {
        get => _discountPercent;
        set
        {
            if (SetProperty(ref _discountPercent, value))
                OnPropertyChanged(nameof(DraftTotal));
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
                if (value is not null)
                {
                    ItemDiscountAmount = value.DiscountAmount;
                    ItemDiscountPercent = value.DiscountPercent;
                }
            }
        }
    }

    public decimal ItemDiscountAmount { get => _itemDiscountAmount; set => SetProperty(ref _itemDiscountAmount, value); }
    public decimal ItemDiscountPercent { get => _itemDiscountPercent; set => SetProperty(ref _itemDiscountPercent, value); }
    public decimal InitialPaymentAmount { get => _initialPaymentAmount; set => SetProperty(ref _initialPaymentAmount, value); }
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
                _exportPdfCommand.NotifyCanExecuteChanged();
                if (value is not null)
                    PaymentAmount = value.BalanceDue;
            }
        }
    }

    public decimal DraftSubtotal => LineItems.Sum(i => i.GrossTotal);
    public decimal DraftTotal
    {
        get
        {
            var gross = DraftSubtotal;
            var itemDisc = LineItems.Sum(i => i.EffectiveDiscount);
            var afterItem = Math.Max(0m, gross - itemDisc);
            var billDisc = Math.Max(0m, DiscountAmount) + (afterItem * Math.Clamp(DiscountPercent, 0m, 100m) / 100m);
            return Math.Max(0m, gross - Math.Min(gross, itemDisc + billDisc));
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
    public ICommand AddCustomItemCommand { get; }
    public ICommand RemoveLineItemCommand { get; }
    public ICommand ApplyItemDiscountCommand => _applyItemDiscountCommand;
    public ICommand ApplyFullDiscountCommand { get; }
    public ICommand ApplyPercentPresetCommand { get; }
    public ICommand FillInitialFullCommand { get; }
    public ICommand CreateInvoiceCommand { get; }
    public ICommand FillBalanceCommand { get; }
    public ICommand RecordPaymentCommand => _recordPaymentCommand;
    public ICommand PrintBillCommand => _printBillCommand;
    public ICommand ExportPdfCommand => _exportPdfCommand;
    public ICommand RefreshCommand { get; }

    public void PreselectCustomer(string? customerName, int? patientId = null)
    {
        CustomerName = customerName;
        _preselectedPatientId = patientId;
    }

    private async Task InitializeAsync()
    {
        if (!await _loadLock.WaitAsync(0)) return;
        try
        {
            var services = await _billingService.GetActiveServicesAsync();
            var medicines = (await _inventoryService.GetMedicinesAsync()).ToList();
            var recent = (await _billingService.GetRecentInvoicesAsync(100)).ToList();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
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

    private void FilterMedicines()
    {
        var prevId = SelectedMedicine?.MedicineId;
        Medicines.Clear();
        var q = PosScanText?.Trim();
        var matches = string.IsNullOrWhiteSpace(q)
            ? _allMedicines
            : _allMedicines.Where(m =>
                m.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(m.Barcode) && m.Barcode.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(m.GenericName) && m.GenericName.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(m.Company) && m.Company.Contains(q, StringComparison.OrdinalIgnoreCase)));

        foreach (var m in matches)
            Medicines.Add(m);

        SelectedMedicine = Medicines.FirstOrDefault(m => m.MedicineId == prevId) ?? Medicines.FirstOrDefault();
    }

    private void ScanOrSearchMedicine()
    {
        var query = PosScanText?.Trim();
        if (string.IsNullOrWhiteSpace(query)) return;

        var exactBarcode = _allMedicines.FirstOrDefault(m =>
            !string.IsNullOrWhiteSpace(m.Barcode) &&
            m.Barcode.Equals(query, StringComparison.OrdinalIgnoreCase));

        var target = exactBarcode;
        if (target is null && Medicines.Count == 1)
            target = Medicines[0];
        else if (target is null)
            target = _allMedicines.FirstOrDefault(m => m.Name.Equals(query, StringComparison.OrdinalIgnoreCase));

        if (target is null)
        {
            StatusMessage = Medicines.Count > 0
                ? $"Found {Medicines.Count} matches — select one from Medicine tab."
                : $"No medicine found for '{query}'.";
            return;
        }

        var existing = LineItems.FirstOrDefault(i => i.MedicineId == target.MedicineId);
        var nextQty = (existing?.Quantity ?? 0) + 1;
        if (target.CurrentStock < nextQty)
        {
            StatusMessage = $"Insufficient stock for {target.Name} (Available: {target.CurrentStock}).";
            return;
        }

        if (existing is not null)
        {
            existing.Quantity = nextQty;
            var idx = LineItems.IndexOf(existing);
            if (idx >= 0) LineItems[idx] = existing;
        }
        else
        {
            LineItems.Add(new InvoiceItem
            {
                ItemType = BillItemType.Medicine,
                MedicineId = target.MedicineId,
                Description = target.Name,
                Quantity = 1,
                UnitPrice = target.SellingPrice
            });
        }

        PosScanText = string.Empty;
        StatusMessage = $"Added {target.Name} (Rs. {target.SellingPrice:N0}).";
        OnPropertyChanged(nameof(DraftSubtotal));
        OnPropertyChanged(nameof(DraftTotal));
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
        OnPropertyChanged(nameof(DraftSubtotal));
        OnPropertyChanged(nameof(DraftTotal));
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
        OnPropertyChanged(nameof(DraftSubtotal));
        OnPropertyChanged(nameof(DraftTotal));
    }

    private void AddMedicine()
    {
        if (SelectedMedicine is null || MedicineQuantity <= 0) return;
        if (SelectedMedicine.CurrentStock < MedicineQuantity)
        {
            StatusMessage = $"Insufficient stock for {SelectedMedicine.Name} (Available: {SelectedMedicine.CurrentStock}).";
            return;
        }

        LineItems.Add(new InvoiceItem
        {
            ItemType = BillItemType.Medicine,
            MedicineId = SelectedMedicine.MedicineId,
            Description = SelectedMedicine.Name,
            Quantity = MedicineQuantity,
            UnitPrice = SelectedMedicine.SellingPrice
        });
        StatusMessage = null;
        OnPropertyChanged(nameof(DraftSubtotal));
        OnPropertyChanged(nameof(DraftTotal));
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
        OnPropertyChanged(nameof(DraftSubtotal));
        OnPropertyChanged(nameof(DraftTotal));
    }

    private void RemoveLineItem(InvoiceItem? item)
    {
        if (item is not null && LineItems.Remove(item))
        {
            OnPropertyChanged(nameof(DraftSubtotal));
            OnPropertyChanged(nameof(DraftTotal));
        }
    }

    private void ApplyItemDiscount()
    {
        if (SelectedLineItem is null) return;
        SelectedLineItem.DiscountAmount = Math.Max(0m, ItemDiscountAmount);
        SelectedLineItem.DiscountPercent = Math.Clamp(ItemDiscountPercent, 0m, 100m);

        var idx = LineItems.IndexOf(SelectedLineItem);
        if (idx >= 0)
        {
            var updated = SelectedLineItem;
            LineItems[idx] = updated;
            SelectedLineItem = updated;
        }

        OnPropertyChanged(nameof(DraftSubtotal));
        OnPropertyChanged(nameof(DraftTotal));
    }

    private async Task CreateInvoiceAsync()
    {
        var result = await _billingService.CreateInvoiceAsync(
            _preselectedPatientId,
            null,
            LineItems.ToList(),
            Notes,
            InitialPaymentAmount,
            InitialPaymentMethod,
            DiscountAmount,
            DiscountPercent,
            DiscountReason,
            CustomerName);

        if (!result.Success)
        {
            await Dispatcher.UIThread.InvokeAsync(() => StatusMessage = result.ErrorMessage);
            return;
        }

        _allMedicines = (await _inventoryService.GetMedicinesAsync()).ToList();

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            LineItems.Clear();
            CustomerName = string.Empty;
            _preselectedPatientId = null;
            Notes = string.Empty;
            DiscountAmount = 0m;
            DiscountPercent = 0m;
            DiscountReason = string.Empty;
            InitialPaymentAmount = 0m;
            OnPropertyChanged(nameof(DraftSubtotal));
            OnPropertyChanged(nameof(DraftTotal));
            StatusMessage = $"Bill {result.Data?.BillNumber} created ({result.Data?.Status}).";
            FilterMedicines();
        });

        await LoadRecentInvoicesAsync();
        await Dispatcher.UIThread.InvokeAsync(() =>
            SelectedInvoice = Invoices.FirstOrDefault(i => i.InvoiceId == result.Data?.InvoiceId));
    }

    private async Task RecordPaymentAsync()
    {
        if (SelectedInvoice is null) return;
        var targetId = SelectedInvoice.InvoiceId;
        var billNumber = SelectedInvoice.BillNumber;
        var result = await _billingService.RecordPaymentAsync(targetId, PaymentAmount, PaymentMethod);
        await Dispatcher.UIThread.InvokeAsync(() =>
            StatusMessage = result.Success ? $"Payment recorded on {billNumber}." : result.ErrorMessage);
        await LoadRecentInvoicesAsync();
        await Dispatcher.UIThread.InvokeAsync(() =>
            SelectedInvoice = Invoices.FirstOrDefault(i => i.InvoiceId == targetId));
    }

    private async Task PrintBillAsync()
    {
        if (SelectedInvoice is null) return;
        var clinic = await _billingService.GetClinicProfileAsync();
        await ReceiptPrintHelper.ShowBillSlipAsync(SelectedInvoice, clinic);
        StatusMessage = $"Displayed receipt for {SelectedInvoice.BillNumber}.";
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
                "Save Bill Receipt PDF",
                $"{billLabel}.pdf",
                "pdf",
                "PDF Files",
                "pdf");

            if (string.IsNullOrWhiteSpace(path)) return;

            var clinic = await _billingService.GetClinicProfileAsync();
            _pdfExporter.ExportInvoice(SelectedInvoice, clinic, path);
            StatusMessage = $"Receipt exported to {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not export PDF: {ex.Message}";
        }
    }
}
