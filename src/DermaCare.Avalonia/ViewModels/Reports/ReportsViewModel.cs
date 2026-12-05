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

namespace DermaCare.Avalonia.ViewModels.Reports;

public class ReportsViewModel : ViewModelBase
{
    private readonly IReportService _reportService;
    private readonly IBillingService _billingService;
    private readonly IInventoryService _inventoryService;
    private readonly IPatientService _patientService;
    private readonly IAdminService _adminService;
    private readonly PharmacyPosStore _posStore;
    private readonly IFileDialogService _fileDialogService;
    private readonly ExcelReportExporter _excelExporter;
    private readonly PdfReportExporter _pdfExporter;
    private readonly CloudAutoSyncManager _autoSync;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private DateTime _fromDate = DateTime.Today.AddDays(-6);
    private DateTime _toDate = DateTime.Today;
    private string? _supplierFilter;
    private string? _categoryFilter;
    private string? _medicineFilter;
    private string? _batchFilter;
    private int _velocityDays = 30;
    private ClinicReportSummary? _summary;
    private string? _statusMessage;
    private bool _isStatusError;

    private readonly AsyncRelayCommand _exportExcelCommand;
    private readonly AsyncRelayCommand _exportPdfCommand;
    private readonly AsyncRelayCommand _exportSupplierPdfCommand;
    private readonly AsyncRelayCommand _exportFullA4PdfCommand;

    public ReportsViewModel(
        IReportService reportService,
        IBillingService billingService,
        IInventoryService inventoryService,
        IPatientService patientService,
        IAdminService adminService,
        PharmacyPosStore posStore,
        IFileDialogService fileDialogService,
        ExcelReportExporter excelExporter,
        PdfReportExporter pdfExporter,
        CloudAutoSyncManager autoSync)
    {
        _reportService = reportService;
        _billingService = billingService;
        _inventoryService = inventoryService;
        _patientService = patientService;
        _adminService = adminService;
        _posStore = posStore;
        _fileDialogService = fileDialogService;
        _excelExporter = excelExporter;
        _pdfExporter = pdfExporter;
        _autoSync = autoSync;

        Appointments = new ObservableCollection<Appointment>();
        WalkInVisits = new ObservableCollection<Appointment>();
        Invoices = new ObservableCollection<Invoice>();
        RevenueByMethod = new ObservableCollection<PaymentMethodSummary>();
        SupplierReports = new ObservableCollection<SupplierReportSummary>();
        SupplierBatchDetails = new ObservableCollection<SupplierBatchDetail>();
        SupplierMovements = new ObservableCollection<SupplierMovementItem>();
        StockItems = new ObservableCollection<Medicine>();
        ExpiringBatches = new ObservableCollection<MedicineBatch>();
        Patients = new ObservableCollection<Patient>();
        StaffUsers = new ObservableCollection<User>();
        AuditLogs = new ObservableCollection<AuditLog>();
        StockValuationRows = new ObservableCollection<StockValuationRow>();
        StockLedgerEntries = new ObservableCollection<StockLedgerEntry>();
        SupplierPayables = new ObservableCollection<SupplierPayableSummary>();
        SupplierLedgerEntries = new ObservableCollection<SupplierLedgerEntry>();
        ProfitMarginRows = new ObservableCollection<ProfitMarginRow>();
        VelocityRows = new ObservableCollection<StockMovementVelocityRow>();
        VelocityDaysOptions = new[] { 30, 60, 90 };

        DailyClosingCommand = new AsyncRelayCommand(async () =>
        {
            FromDate = DateTime.Today;
            ToDate = DateTime.Today;
            await LoadReportAsync();
        });
        WeeklyReportCommand = new AsyncRelayCommand(async () =>
        {
            FromDate = DateTime.Today.AddDays(-6);
            ToDate = DateTime.Today;
            await LoadReportAsync();
        });
        MonthlyReportCommand = new AsyncRelayCommand(async () =>
        {
            FromDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            ToDate = DateTime.Today;
            await LoadReportAsync();
        });

        GenerateCommand = new AsyncRelayCommand(LoadReportAsync);
        _exportExcelCommand = new AsyncRelayCommand(ExportExcelAsync, () => _summary is not null);
        _exportPdfCommand = new AsyncRelayCommand(ExportPdfAsync, () => _summary is not null);
        _exportSupplierPdfCommand = new AsyncRelayCommand(ExportSupplierPdfAsync, () => SupplierReports.Count > 0 || SupplierBatchDetails.Count > 0);
        _exportFullA4PdfCommand = new AsyncRelayCommand(ExportFullA4PdfAsync, () => _summary is not null);
        ExportLedgerCsvCommand = new AsyncRelayCommand(ExportValuationCsvAsync);
        SyncCloudCommand = new AsyncRelayCommand(SyncCloudAsync);

        _ = LoadReportAsync();
    }

    public ObservableCollection<Appointment> Appointments { get; }
    public ObservableCollection<Appointment> WalkInVisits { get; }
    public ObservableCollection<Invoice> Invoices { get; }
    public ObservableCollection<PaymentMethodSummary> RevenueByMethod { get; }
    public ObservableCollection<SupplierReportSummary> SupplierReports { get; }
    public ObservableCollection<SupplierBatchDetail> SupplierBatchDetails { get; }
    public ObservableCollection<SupplierMovementItem> SupplierMovements { get; }
    public ObservableCollection<Medicine> StockItems { get; }
    public ObservableCollection<MedicineBatch> ExpiringBatches { get; }
    public ObservableCollection<Patient> Patients { get; }
    public ObservableCollection<User> StaffUsers { get; }
    public ObservableCollection<AuditLog> AuditLogs { get; }
    public ObservableCollection<StockValuationRow> StockValuationRows { get; }
    public ObservableCollection<StockLedgerEntry> StockLedgerEntries { get; }
    public ObservableCollection<SupplierPayableSummary> SupplierPayables { get; }
    public ObservableCollection<SupplierLedgerEntry> SupplierLedgerEntries { get; }
    public ObservableCollection<ProfitMarginRow> ProfitMarginRows { get; }
    public ObservableCollection<StockMovementVelocityRow> VelocityRows { get; }
    public int[] VelocityDaysOptions { get; }

    public DateTime FromDate { get => _fromDate; set => SetProperty(ref _fromDate, value); }
    public DateTime ToDate { get => _toDate; set => SetProperty(ref _toDate, value); }
    public string? SupplierFilter { get => _supplierFilter; set => SetProperty(ref _supplierFilter, value); }
    public string? CategoryFilter { get => _categoryFilter; set => SetProperty(ref _categoryFilter, value); }
    public string? MedicineFilter { get => _medicineFilter; set => SetProperty(ref _medicineFilter, value); }
    public string? BatchFilter { get => _batchFilter; set => SetProperty(ref _batchFilter, value); }
    public int VelocityDays { get => _velocityDays; set => SetProperty(ref _velocityDays, value); }

    public decimal TotalValuationCost => StockValuationRows.Sum(r => r.CostValue);
    public decimal TotalValuationRetail => StockValuationRows.Sum(r => r.RetailValue);
    public decimal TotalValuationProfit => StockValuationRows.Sum(r => r.PotentialProfit);
    public decimal TotalPayableBalance => SupplierPayables.Sum(s => s.RemainingPayable);
    public decimal TotalMarginRevenue => ProfitMarginRows.Sum(p => p.Revenue);
    public decimal TotalMarginProfit => ProfitMarginRows.Sum(p => p.NetProfit);
    public decimal TotalSupplierPurchaseCost => SupplierReports.Sum(s => s.PurchaseCost);
    public int TotalSupplierReturnedUnits => SupplierReports.Sum(s => s.UnitsReturned);
    public decimal TotalSupplierReturnedCost => SupplierReports.Sum(s => s.ReturnCost);
    public int TotalSupplierDispensedUnits => SupplierMovements.Where(m => m.MovementType == nameof(StockTransactionType.Dispensed)).Sum(m => m.Quantity);

    public int TotalAppointments => _summary?.TotalAppointments ?? 0;
    public int CompletedAppointments => _summary?.CompletedAppointments ?? 0;
    public int NewPatients => _summary?.NewPatients ?? 0;
    public decimal TotalBilled => _summary?.TotalBilled ?? 0m;
    public decimal TotalCollected => _summary?.TotalCollected ?? 0m;

    public string? StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public bool IsStatusError
    {
        get => _isStatusError;
        set
        {
            if (SetProperty(ref _isStatusError, value))
                OnPropertyChanged(nameof(StatusForeground));
        }
    }

    public string StatusForeground => IsStatusError ? "#D32F2F" : "#00796B";

    public ICommand DailyClosingCommand { get; }
    public ICommand WeeklyReportCommand { get; }
    public ICommand MonthlyReportCommand { get; }
    public ICommand GenerateCommand { get; }
    public ICommand ExportExcelCommand => _exportExcelCommand;
    public ICommand ExportPdfCommand => _exportPdfCommand;
    public ICommand ExportSupplierPdfCommand => _exportSupplierPdfCommand;
    public ICommand ExportFullA4PdfCommand => _exportFullA4PdfCommand;
    public ICommand ExportLedgerCsvCommand { get; }
    public ICommand SyncCloudCommand { get; }

    private async Task LoadReportAsync()
    {
        if (!await _loadLock.WaitAsync(0)) return;
        try
        {
            var summary = await _reportService.GenerateSummaryAsync(FromDate, ToDate);
            var supplierRows = await _reportService.GetSupplierReportAsync(FromDate, ToDate, SupplierFilter);
            var detailRows = await _reportService.GetSupplierBatchDetailsAsync(FromDate, ToDate, SupplierFilter);
            var movementRows = _reportService is SqliteReportService sqliteReport
                ? await sqliteReport.GetSupplierMovementsAsync(FromDate, ToDate, SupplierFilter)
                : Array.Empty<SupplierMovementItem>();

            var meds = await _inventoryService.GetMedicinesAsync();
            var alertDays = _posStore.GetSettings().ExpiryAlertDaysAhead;
            var expBatches = await _inventoryService.GetExpiringBatchesAsync(alertDays);
            var patients = await _patientService.SearchAsync(null);
            var users = await _adminService.GetUsersAsync();
            var logs = await _adminService.GetRecentAuditLogsAsync(100);
            var metaMap = _posStore.GetAllItemMetadata();
            var exp90 = await _inventoryService.GetExpiringBatchesAsync(90);

            var catTerm = CategoryFilter?.Trim();
            var medTerm = MedicineFilter?.Trim();
            var batchTerm = BatchFilter?.Trim();

            var filteredMeds = meds.Where(m =>
                (string.IsNullOrWhiteSpace(catTerm) || m.Category.Contains(catTerm, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrWhiteSpace(medTerm) || m.Name.Contains(medTerm, StringComparison.OrdinalIgnoreCase) || (m.GenericName?.Contains(medTerm, StringComparison.OrdinalIgnoreCase) ?? false))
            ).ToList();

            var valuationRows = filteredMeds.Select(m =>
            {
                metaMap.TryGetValue(m.MedicineId, out var meta);
                var costPrice = meta?.AverageCost > 0 ? meta.AverageCost : m.PurchasePrice;
                var costVal = Math.Round(m.CurrentStock * costPrice, 2);
                var retailVal = Math.Round(m.CurrentStock * m.SellingPrice, 2);
                var packDisplay = PharmacyPosStore.FormatPackAndLoose(m.CurrentStock, meta?.PackSize ?? 1);
                var nearest = exp90.Where(b => b.MedicineId == m.MedicineId && b.QuantityRemaining > 0)
                                   .OrderBy(b => b.ExpiryDate)
                                   .Select(b => (DateTime?)b.ExpiryDate)
                                   .FirstOrDefault();
                var daysToExp = nearest.HasValue ? (nearest.Value.Date - DateTime.Today).Days : 999;
                var bucket = !nearest.HasValue ? "OK" : daysToExp <= 30 ? "<=30d" : daysToExp <= 60 ? "<=60d" : daysToExp <= 90 ? "<=90d" : "OK";
                return new StockValuationRow(
                    m.MedicineId, m.Name, m.Category, meta?.SubCategory ?? string.Empty,
                    packDisplay, m.CurrentStock, costPrice, m.SellingPrice,
                    costVal, retailVal, retailVal - costVal,
                    m.CurrentStock <= m.MinStockLevel, nearest, bucket);
            }).ToList();

            var selectedMedId = string.IsNullOrWhiteSpace(medTerm)
                ? (int?)null
                : meds.FirstOrDefault(m => m.Name.Contains(medTerm, StringComparison.OrdinalIgnoreCase))?.MedicineId;
            var stockLedger = _posStore.GetStockLedgerEntries(FromDate, ToDate, selectedMedId, batchTerm);
            var supPayables = _posStore.GetSupplierPayableSummaries(SupplierFilter);
            var supLedger = _posStore.GetSupplierLedgerEntries(FromDate, ToDate, SupplierFilter);

            var medById = meds.ToDictionary(m => m.MedicineId);
            var profitMap = new Dictionary<string, (string Category, string Kind, int Qty, decimal Rev, decimal Cogs)>(StringComparer.OrdinalIgnoreCase);
            foreach (var inv in summary.Invoices)
            {
                foreach (var item in inv.Items)
                {
                    var key = item.Description;
                    var cat = "Service";
                    var kind = item.ItemType.ToString();
                    var unitCost = 0m;
                    if (item.MedicineId.HasValue && medById.TryGetValue(item.MedicineId.Value, out var med))
                    {
                        cat = med.Category;
                        metaMap.TryGetValue(med.MedicineId, out var meta);
                        unitCost = meta?.AverageCost > 0 ? meta.AverageCost : med.PurchasePrice;
                    }
                    if (!string.IsNullOrWhiteSpace(catTerm) && !cat.Contains(catTerm, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.IsNullOrWhiteSpace(medTerm) && !key.Contains(medTerm, StringComparison.OrdinalIgnoreCase))
                        continue;

                    profitMap.TryGetValue(key, out var cur);
                    cur.Category = cat;
                    cur.Kind = kind;
                    cur.Qty += item.Quantity;
                    cur.Rev += item.LineTotal;
                    cur.Cogs += unitCost * item.Quantity;
                    profitMap[key] = cur;
                }
            }
            var marginRows = profitMap.Select(kvp =>
            {
                var net = kvp.Value.Rev - kvp.Value.Cogs;
                var pct = kvp.Value.Rev > 0 ? Math.Round(net / kvp.Value.Rev * 100m, 1) : 0m;
                return new ProfitMarginRow(kvp.Key, kvp.Value.Category, kvp.Value.Kind, kvp.Value.Qty, kvp.Value.Rev, kvp.Value.Cogs, net, pct);
            }).OrderByDescending(r => r.NetProfit).ToList();

            var velFrom = DateTime.Today.AddDays(-Math.Max(1, VelocityDays));
            var velLedger = _posStore.GetStockLedgerEntries(velFrom, DateTime.Today, null, null);
            var soldByMed = velLedger
                .Where(l => l.EntryType is "Sale" or "Procedure")
                .GroupBy(l => l.MedicineId)
                .ToDictionary(g => g.Key, g => (Units: g.Sum(x => x.QtyOut), Last: (DateTime?)g.Max(x => x.EntryDate)));
            var velocityRows = filteredMeds.Select(m =>
            {
                soldByMed.TryGetValue(m.MedicineId, out var s);
                var status = s.Units == 0 ? $"DEAD ({VelocityDays}d)" : s.Units >= 15 ? "FAST-MOVING" : "NORMAL";
                return new StockMovementVelocityRow(m.MedicineId, m.Name, m.Category, m.CurrentStock, s.Units, s.Last, status);
            }).OrderByDescending(v => v.UnitsSold).ToList();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _summary = summary;

                Appointments.Clear();
                WalkInVisits.Clear();
                foreach (var a in summary.Appointments)
                {
                    Appointments.Add(a);
                    if (a.Type == AppointmentType.WalkIn) WalkInVisits.Add(a);
                }

                Invoices.Clear();
                foreach (var i in summary.Invoices) Invoices.Add(i);

                RevenueByMethod.Clear();
                foreach (var m in summary.RevenueByMethod) RevenueByMethod.Add(m);

                SupplierReports.Clear();
                foreach (var s in supplierRows) SupplierReports.Add(s);

                SupplierBatchDetails.Clear();
                foreach (var d in detailRows) SupplierBatchDetails.Add(d);

                SupplierMovements.Clear();
                foreach (var mv in movementRows) SupplierMovements.Add(mv);

                StockItems.Clear();
                foreach (var med in meds) StockItems.Add(med);

                ExpiringBatches.Clear();
                foreach (var b in expBatches) ExpiringBatches.Add(b);

                Patients.Clear();
                foreach (var p in patients) Patients.Add(p);

                StaffUsers.Clear();
                foreach (var u in users) StaffUsers.Add(u);

                AuditLogs.Clear();
                foreach (var l in logs) AuditLogs.Add(l);

                StockValuationRows.Clear();
                foreach (var vr in valuationRows) StockValuationRows.Add(vr);

                StockLedgerEntries.Clear();
                foreach (var sl in stockLedger) StockLedgerEntries.Add(sl);

                SupplierPayables.Clear();
                foreach (var sp in supPayables) SupplierPayables.Add(sp);

                SupplierLedgerEntries.Clear();
                foreach (var sle in supLedger) SupplierLedgerEntries.Add(sle);

                ProfitMarginRows.Clear();
                foreach (var pm in marginRows) ProfitMarginRows.Add(pm);

                VelocityRows.Clear();
                foreach (var vel in velocityRows) VelocityRows.Add(vel);

                OnPropertyChanged(nameof(TotalAppointments));
                OnPropertyChanged(nameof(CompletedAppointments));
                OnPropertyChanged(nameof(NewPatients));
                OnPropertyChanged(nameof(TotalBilled));
                OnPropertyChanged(nameof(TotalCollected));
                OnPropertyChanged(nameof(TotalSupplierPurchaseCost));
                OnPropertyChanged(nameof(TotalSupplierReturnedUnits));
                OnPropertyChanged(nameof(TotalSupplierReturnedCost));
                OnPropertyChanged(nameof(TotalSupplierDispensedUnits));
                OnPropertyChanged(nameof(TotalValuationCost));
                OnPropertyChanged(nameof(TotalValuationRetail));
                OnPropertyChanged(nameof(TotalValuationProfit));
                OnPropertyChanged(nameof(TotalPayableBalance));
                OnPropertyChanged(nameof(TotalMarginRevenue));
                OnPropertyChanged(nameof(TotalMarginProfit));

                _exportExcelCommand.NotifyCanExecuteChanged();
                _exportPdfCommand.NotifyCanExecuteChanged();
                _exportSupplierPdfCommand.NotifyCanExecuteChanged();
                _exportFullA4PdfCommand.NotifyCanExecuteChanged();

                StatusMessage = $"Showing report for {FromDate:dd/MM/yyyy} – {ToDate:dd/MM/yyyy}.";
            });
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private async Task ExportExcelAsync()
    {
        if (_summary is null) return;
        try
        {
            var path = await _fileDialogService.SaveFileAsync(
                "Export Clinic Report to Excel",
                $"DermaCare_Report_{FromDate:yyyyMMdd}_{ToDate:yyyyMMdd}.xlsx",
                "xlsx",
                "Excel Workbook",
                "xlsx");

            if (string.IsNullOrWhiteSpace(path)) return;
            _excelExporter.ExportSummary(_summary, path);
            StatusMessage = $"Report exported to {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not export Excel: {ex.Message}";
        }
    }

    private async Task ExportPdfAsync()
    {
        if (_summary is null) return;
        try
        {
            var path = await _fileDialogService.SaveFileAsync(
                "Export Clinic Report PDF",
                $"DermaCare_Report_{FromDate:yyyyMMdd}_{ToDate:yyyyMMdd}.pdf",
                "pdf",
                "PDF Files",
                "pdf");

            if (string.IsNullOrWhiteSpace(path)) return;
            var clinic = await _billingService.GetClinicProfileAsync();
            _pdfExporter.ExportSummaryReport(_summary, FromDate, ToDate, clinic, path);
            StatusMessage = $"PDF report exported to {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not export PDF: {ex.Message}";
        }
    }

    private async Task ExportSupplierPdfAsync()
    {
        try
        {
            var path = await _fileDialogService.SaveFileAsync(
                "Export Supplier Report PDF",
                $"DermaCare_SupplierReport_{FromDate:yyyyMMdd}_{ToDate:yyyyMMdd}.pdf",
                "pdf",
                "PDF Files",
                "pdf");

            if (string.IsNullOrWhiteSpace(path)) return;
            var clinic = await _billingService.GetClinicProfileAsync();
            _pdfExporter.ExportSupplierReport(SupplierReports.ToList(), SupplierBatchDetails.ToList(), FromDate, ToDate, clinic, path);
            StatusMessage = $"Supplier PDF exported to {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not export Supplier PDF: {ex.Message}";
        }
    }

    private async Task ExportFullA4PdfAsync()
    {
        if (_summary is null) return;
        try
        {
            var path = await _fileDialogService.SaveFileAsync(
                "Export Full Clinic A4 Report PDF",
                $"DermaCare_FullA4Report_{FromDate:yyyyMMdd}_{ToDate:yyyyMMdd}.pdf",
                "pdf",
                "PDF Files",
                "pdf");

            if (string.IsNullOrWhiteSpace(path)) return;
            var clinic = await _billingService.GetClinicProfileAsync();
            SalesSlipPdfExporter.ExportFullClinicA4Report(
                clinic,
                FromDate,
                ToDate,
                _summary,
                StockItems.ToList(),
                ExpiringBatches.ToList(),
                Patients.ToList(),
                StaffUsers.ToList(),
                AuditLogs.ToList(),
                path);
            StatusMessage = $"Comprehensive A4 PDF exported to {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not export Full A4 PDF: {ex.Message}";
        }
    }

    private async Task SyncCloudAsync()
    {
        if (_summary is null)
        {
            IsStatusError = true;
            StatusMessage = "Generate a report first.";
            return;
        }

        IsStatusError = false;
        StatusMessage = $"Syncing reports to {CloudSyncClient.ActiveServerUrl}...";

        var res = await _autoSync.SyncNowAsync();

        IsStatusError = !res.Success;
        StatusMessage = res.Success
            ? $"Synced all reports to {CloudSyncClient.ActiveServerUrl} at {DateTime.Now:HH:mm:ss} (Mobile App & Web)."
            : (res.ErrorMessage ?? "Cloud sync failed.");
    }

    private async Task ExportValuationCsvAsync()
    {
        try
        {
            var path = await _fileDialogService.SaveFileAsync(
                "Export Stock Valuation & Ledger CSV",
                $"DermaCare_StockValuation_{DateTime.Today:yyyyMMdd}.csv",
                "csv",
                "CSV Files",
                "csv");
            if (string.IsNullOrWhiteSpace(path)) return;

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("Medicine,Category,SubCategory,PackDisplay,CurrentStock,CostPrice,RetailPrice,CostValue,RetailValue,PotentialProfit,ExpiryBucket");
            foreach (var r in StockValuationRows)
                sb.AppendLine($"\"{r.Name.Replace("\"", "\"\"")}\",\"{r.Category}\",\"{r.SubCategory}\",\"{r.PackDisplay}\",{r.CurrentStock},{r.CostPrice},{r.RetailPrice},{r.CostValue},{r.RetailValue},{r.PotentialProfit},{r.ExpiryBucket}");
            await System.IO.File.WriteAllTextAsync(path, sb.ToString());
            StatusMessage = $"Exported Stock Valuation CSV to {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not export CSV: {ex.Message}";
        }
    }
}
