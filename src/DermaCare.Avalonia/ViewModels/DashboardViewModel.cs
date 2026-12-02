using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.Helpers;
using DermaCare.Avalonia.ViewModels.Appointments;
using DermaCare.Avalonia.ViewModels.Billing;
using DermaCare.Avalonia.ViewModels.Inventory;
using DermaCare.Avalonia.ViewModels.Reports;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.ViewModels;

public class DashboardViewModel : ViewModelBase
{
    private readonly ICurrentSession _session;
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly IAppointmentService _appointmentService;
    private readonly IDoctorService _doctorService;
    private readonly IInventoryService _inventoryService;
    private readonly IBillingService _billingService;
    private readonly IReportService _reportService;
    private readonly INavigationService _navigationService;
    private readonly PharmacyPosStore _posStore;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private int _todaysAppointmentCount;
    private int _lowStockCount;
    private int _expiringSoonCount;
    private int _expiryAlertDays = 15;
    private decimal _todaysRevenue;
    private decimal _todaysDiscounts;
    private decimal _myTodaysRevenue;
    private int _myTodaysBillCount;
    private int _pendingQueueCount;
    private Appointment? _currentToken;
    private Appointment? _nextWaitingToken;

    public DashboardViewModel(
        ICurrentSession session,
        IAppointmentRepository appointmentRepository,
        IAppointmentService appointmentService,
        IDoctorService doctorService,
        IInventoryService inventoryService,
        IBillingService billingService,
        IReportService reportService,
        INavigationService navigationService,
        PharmacyPosStore posStore)
    {
        _session = session;
        _appointmentRepository = appointmentRepository;
        _appointmentService = appointmentService;
        _doctorService = doctorService;
        _inventoryService = inventoryService;
        _billingService = billingService;
        _reportService = reportService;
        _navigationService = navigationService;
        _posStore = posStore;

        TodaysQueue = new ObservableCollection<Appointment>();
        ReceptionistSummaries = new ObservableCollection<ReceptionistRevenueSummary>();

        RefreshCommand = new AsyncRelayCommand(LoadSummaryAsync);
        OpenSaleSummaryCommand = new RelayCommand(() => _navigationService.NavigateTo<SaleSummaryViewModel>());
        OpenPosCommand = new RelayCommand(() => _navigationService.NavigateTo<InvoiceViewModel>());
        OpenBookTokenCommand = new RelayCommand(() =>
            _navigationService.NavigateTo<AppointmentFormViewModel>(vm => _ = vm.InitializeAsync(false, DateTime.Today)));
        OpenTokensCommand = new RelayCommand(() => _navigationService.NavigateTo<TokenViewModel>());
        OpenInventoryCommand = new RelayCommand(() => _navigationService.NavigateTo<InventoryViewModel>());
        IssueWalkInTokenCommand = new AsyncRelayCommand(IssueWalkInTokenAsync);
        CallNextTokenCommand = new AsyncRelayCommand(CallNextTokenAsync);
        PrintTokenCommand = new AsyncRelayCommand<Appointment?>(async appt =>
        {
            if (appt is not null)
            {
                var clinic = await _billingService.GetClinicProfileAsync();
                await ReceiptPrintHelper.ShowTokenSlipAsync(appt, clinic);
            }
        });
        CallTokenCommand = new AsyncRelayCommand<Appointment?>(async appt =>
        {
            if (appt is not null)
            {
                await _appointmentService.UpdateStatusAsync(appt.AppointmentId, AppointmentStatus.InProgress);
                await LoadSummaryAsync();
            }
        });
        CompleteTokenCommand = new AsyncRelayCommand<Appointment?>(async appt =>
        {
            if (appt is not null)
            {
                await _appointmentService.UpdateStatusAsync(appt.AppointmentId, AppointmentStatus.Completed);
                await LoadSummaryAsync();
            }
        });

        _ = LoadSummaryAsync();
    }

    public ObservableCollection<Appointment> TodaysQueue { get; }
    public ObservableCollection<ReceptionistRevenueSummary> ReceptionistSummaries { get; }

    public bool IsAdmin => _session.IsAdmin;
    public bool IsReceptionist => _session.IsReceptionist;

    public string WelcomeTitle => _session.CurrentUser is null
        ? "Welcome to DermaCare Clinic"
        : $"Welcome, {_session.CurrentUser.FullName}";

    public string Subtitle => _session.IsAdmin
        ? "Doctor / Admin Control Center — Full Clinic Overview"
        : "Receptionist Front Desk — Appointments, Tokens & POS";

    public int TodaysAppointmentCount { get => _todaysAppointmentCount; private set => SetProperty(ref _todaysAppointmentCount, value); }
    public int LowStockCount { get => _lowStockCount; private set => SetProperty(ref _lowStockCount, value); }
    public int ExpiringSoonCount { get => _expiringSoonCount; private set => SetProperty(ref _expiringSoonCount, value); }
    public int ExpiryAlertDays { get => _expiryAlertDays; private set => SetProperty(ref _expiryAlertDays, value); }
    public decimal TodaysRevenue { get => _todaysRevenue; private set => SetProperty(ref _todaysRevenue, value); }
    public decimal TodaysDiscounts { get => _todaysDiscounts; private set => SetProperty(ref _todaysDiscounts, value); }
    public decimal MyTodaysRevenue { get => _myTodaysRevenue; private set => SetProperty(ref _myTodaysRevenue, value); }
    public int MyTodaysBillCount { get => _myTodaysBillCount; private set => SetProperty(ref _myTodaysBillCount, value); }
    public int PendingQueueCount { get => _pendingQueueCount; private set => SetProperty(ref _pendingQueueCount, value); }

    public string CurrentTokenNumber => _currentToken?.TokenNumber ?? "---";
    public string CurrentTokenPatient => _currentToken is not null
        ? $"{_currentToken.DisplayPatientName} ({_currentToken.Type})"
        : "No patient currently in room";
    public string NextWaitingText => _nextWaitingToken is not null
        ? $"Next Waiting: {_nextWaitingToken.TokenNumber} — {_nextWaitingToken.DisplayPatientName}"
        : "No waiting tokens in queue";

    public ICommand RefreshCommand { get; }
    public ICommand OpenSaleSummaryCommand { get; }
    public ICommand OpenPosCommand { get; }
    public ICommand OpenBookTokenCommand { get; }
    public ICommand OpenTokensCommand { get; }
    public ICommand IssueWalkInTokenCommand { get; }
    public ICommand CallNextTokenCommand { get; }
    public ICommand OpenInventoryCommand { get; }
    public ICommand PrintTokenCommand { get; }
    public ICommand CallTokenCommand { get; }
    public ICommand CompleteTokenCommand { get; }

    private async Task IssueWalkInTokenAsync()
    {
        var docs = await _doctorService.GetAllActiveAsync();
        var doc = docs.FirstOrDefault();
        var walkIn = new Appointment
        {
            DoctorId = doc?.DoctorId ?? 0,
            AppointmentDate = DateTime.Today,
            AppointmentTime = DateTime.Now.TimeOfDay,
            Type = AppointmentType.WalkIn
        };

        var result = await _appointmentService.BookAsync(walkIn);
        if (result.Success && result.Data is not null)
        {
            result.Data.Doctor = doc;
            var clinic = await _billingService.GetClinicProfileAsync();
            await ReceiptPrintHelper.ShowTokenSlipAsync(result.Data, clinic);
            await LoadSummaryAsync();
        }
    }

    private async Task CallNextTokenAsync()
    {
        if (_currentToken is not null)
            await _appointmentService.UpdateStatusAsync(_currentToken.AppointmentId, AppointmentStatus.Completed);

        if (_nextWaitingToken is not null)
            await _appointmentService.UpdateStatusAsync(_nextWaitingToken.AppointmentId, AppointmentStatus.InProgress);

        await LoadSummaryAsync();
    }

    private async Task LoadSummaryAsync()
    {
        if (!await _loadLock.WaitAsync(0)) return;
        try
        {
            var alertDays = _posStore.GetSettings().ExpiryAlertDaysAhead;
            var today = await _appointmentRepository.GetByDateAsync(DateTime.Today);
            var lowStock = await _inventoryService.GetLowStockMedicinesAsync();
            var expiring = await _inventoryService.GetExpiringBatchesAsync(alertDays);
            var todaysRevenue = await _billingService.GetTodaysRevenueAsync();
            var todaysDiscounts = await _billingService.GetTodaysDiscountsAsync();

            var userId = _session.CurrentUser?.UserId ?? 0;
            decimal myRevenue = 0;
            int myBillCount = 0;
            if (userId > 0)
            {
                myRevenue = await _billingService.GetTodaysRevenueByUserAsync(userId);
                myBillCount = await _billingService.GetTodaysBillCountAsync(userId);
            }

            var adminReport = _session.IsAdmin
                ? await _reportService.GenerateSummaryAsync(DateTime.Today, DateTime.Today)
                : null;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                TodaysQueue.Clear();
                foreach (var a in today.Where(a => !string.IsNullOrWhiteSpace(a.TokenNumber) && a.Status != AppointmentStatus.Cancelled))
                    TodaysQueue.Add(a);

                TodaysAppointmentCount = TodaysQueue.Count;
                PendingQueueCount = TodaysQueue.Count(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed or AppointmentStatus.InProgress);

                _currentToken = TodaysQueue.FirstOrDefault(a => a.Status == AppointmentStatus.InProgress);
                _nextWaitingToken = TodaysQueue.FirstOrDefault(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed);
                OnPropertyChanged(nameof(CurrentTokenNumber));
                OnPropertyChanged(nameof(CurrentTokenPatient));
                OnPropertyChanged(nameof(NextWaitingText));

                LowStockCount = lowStock.Count;
                ExpiryAlertDays = alertDays;
                ExpiringSoonCount = expiring.Count;
                TodaysRevenue = todaysRevenue;
                TodaysDiscounts = todaysDiscounts;
                MyTodaysRevenue = myRevenue;
                MyTodaysBillCount = myBillCount;

                if (adminReport is not null)
                {
                    ReceptionistSummaries.Clear();
                    if (adminReport.RevenueByReceptionist is not null)
                    {
                        foreach (var r in adminReport.RevenueByReceptionist)
                            ReceptionistSummaries.Add(r);
                    }
                }
            });
        }
        finally
        {
            _loadLock.Release();
        }
    }
}
