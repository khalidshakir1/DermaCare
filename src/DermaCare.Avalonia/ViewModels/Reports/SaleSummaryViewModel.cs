using System;
using System.Collections.ObjectModel;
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

public class SaleSummaryViewModel : ViewModelBase
{
    private readonly IReportService _reportService;
    private readonly IBillingService _billingService;
    private readonly IFileDialogService _fileDialogService;
    private readonly PdfReportExporter _pdfExporter;
    private readonly ExcelReportExporter _excelExporter;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private DateTime _fromDate = DateTime.Today;
    private DateTime _toDate = DateTime.Today;
    private ClinicReportSummary? _summary;
    private string? _statusMessage;

    private readonly AsyncRelayCommand _exportPdfCommand;
    private readonly AsyncRelayCommand _exportExcelCommand;

    public SaleSummaryViewModel(
        IReportService reportService,
        IBillingService billingService,
        IFileDialogService fileDialogService,
        PdfReportExporter pdfExporter,
        ExcelReportExporter excelExporter)
    {
        _reportService = reportService;
        _billingService = billingService;
        _fileDialogService = fileDialogService;
        _pdfExporter = pdfExporter;
        _excelExporter = excelExporter;

        RevenueByMethod = new ObservableCollection<PaymentMethodSummary>();
        RevenueByReceptionist = new ObservableCollection<ReceptionistRevenueSummary>();
        Invoices = new ObservableCollection<Invoice>();

        TodayCommand = new AsyncRelayCommand(async () =>
        {
            FromDate = DateTime.Today;
            ToDate = DateTime.Today;
            await LoadSummaryAsync();
        });
        YesterdayCommand = new AsyncRelayCommand(async () =>
        {
            var y = DateTime.Today.AddDays(-1);
            FromDate = y;
            ToDate = y;
            await LoadSummaryAsync();
        });
        ThisWeekCommand = new AsyncRelayCommand(async () =>
        {
            FromDate = DateTime.Today.AddDays(-6);
            ToDate = DateTime.Today;
            await LoadSummaryAsync();
        });
        ThisMonthCommand = new AsyncRelayCommand(async () =>
        {
            FromDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            ToDate = DateTime.Today;
            await LoadSummaryAsync();
        });
        GenerateCommand = new AsyncRelayCommand(LoadSummaryAsync);
        _exportPdfCommand = new AsyncRelayCommand(ExportPdfAsync, () => _summary is not null);
        _exportExcelCommand = new AsyncRelayCommand(ExportExcelAsync, () => _summary is not null);

        _ = LoadSummaryAsync();
    }

    public ObservableCollection<PaymentMethodSummary> RevenueByMethod { get; }
    public ObservableCollection<ReceptionistRevenueSummary> RevenueByReceptionist { get; }
    public ObservableCollection<Invoice> Invoices { get; }

    public DateTime FromDate { get => _fromDate; set => SetProperty(ref _fromDate, value); }
    public DateTime ToDate { get => _toDate; set => SetProperty(ref _toDate, value); }

    public decimal TotalBilled => _summary?.TotalBilled ?? 0m;
    public decimal TotalCollected => _summary?.TotalCollected ?? 0m;
    public decimal TotalDiscount => _summary?.TotalDiscount ?? 0m;
    public int TotalBills => _summary?.Invoices.Count ?? 0;
    public int TotalAppointments => _summary?.TotalAppointments ?? 0;
    public int CompletedAppointments => _summary?.CompletedAppointments ?? 0;

    public string? StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public ICommand TodayCommand { get; }
    public ICommand YesterdayCommand { get; }
    public ICommand ThisWeekCommand { get; }
    public ICommand ThisMonthCommand { get; }
    public ICommand GenerateCommand { get; }
    public ICommand ExportPdfCommand => _exportPdfCommand;
    public ICommand ExportExcelCommand => _exportExcelCommand;

    private async Task LoadSummaryAsync()
    {
        if (!await _loadLock.WaitAsync(0)) return;
        try
        {
            var summary = await _reportService.GenerateSummaryAsync(FromDate, ToDate);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _summary = summary;

                RevenueByMethod.Clear();
                foreach (var m in summary.RevenueByMethod)
                    RevenueByMethod.Add(m);

                RevenueByReceptionist.Clear();
                if (summary.RevenueByReceptionist is not null)
                {
                    foreach (var r in summary.RevenueByReceptionist)
                        RevenueByReceptionist.Add(r);
                }

                Invoices.Clear();
                foreach (var inv in summary.Invoices)
                    Invoices.Add(inv);

                OnPropertyChanged(nameof(TotalBilled));
                OnPropertyChanged(nameof(TotalCollected));
                OnPropertyChanged(nameof(TotalDiscount));
                OnPropertyChanged(nameof(TotalBills));
                OnPropertyChanged(nameof(TotalAppointments));
                OnPropertyChanged(nameof(CompletedAppointments));

                _exportPdfCommand.NotifyCanExecuteChanged();
                _exportExcelCommand.NotifyCanExecuteChanged();

                StatusMessage = $"Sale summary for {FromDate:dd/MM/yyyy} – {ToDate:dd/MM/yyyy}";
            });
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private async Task ExportPdfAsync()
    {
        if (_summary is null) return;
        try
        {
            var path = await _fileDialogService.SaveFileAsync(
                "Export Sale Summary PDF",
                $"DermaCare_SaleSummary_{FromDate:yyyyMMdd}_{ToDate:yyyyMMdd}.pdf",
                "pdf",
                "PDF Files",
                "pdf");
            if (string.IsNullOrWhiteSpace(path)) return;
            var clinic = await _billingService.GetClinicProfileAsync();
            _pdfExporter.ExportSummaryReport(_summary, FromDate, ToDate, clinic, path);
            StatusMessage = $"PDF exported to {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not export PDF: {ex.Message}";
        }
    }

    private async Task ExportExcelAsync()
    {
        if (_summary is null) return;
        try
        {
            var path = await _fileDialogService.SaveFileAsync(
                "Export Sale Summary Excel",
                $"DermaCare_SaleSummary_{FromDate:yyyyMMdd}_{ToDate:yyyyMMdd}.xlsx",
                "xlsx",
                "Excel Workbook",
                "xlsx");
            if (string.IsNullOrWhiteSpace(path)) return;
            _excelExporter.ExportSummary(_summary, path);
            StatusMessage = $"Excel exported to {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not export Excel: {ex.Message}";
        }
    }
}
