using System;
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

    public DateTime FromDate { get => _fromDate; set => SetProperty(ref _fromDate, value); }
    public DateTime ToDate { get => _toDate; set => SetProperty(ref _toDate, value); }
    public string? SupplierFilter { get => _supplierFilter; set => SetProperty(ref _supplierFilter, value); }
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

                OnPropertyChanged(nameof(TotalAppointments));
                OnPropertyChanged(nameof(CompletedAppointments));
                OnPropertyChanged(nameof(NewPatients));
                OnPropertyChanged(nameof(TotalBilled));
                OnPropertyChanged(nameof(TotalCollected));
                OnPropertyChanged(nameof(TotalSupplierPurchaseCost));
                OnPropertyChanged(nameof(TotalSupplierReturnedUnits));
                OnPropertyChanged(nameof(TotalSupplierReturnedCost));
                OnPropertyChanged(nameof(TotalSupplierDispensedUnits));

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
}
