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
    private int _selectedQueueTabIndex;
    private Appointment? _currentToken;
    private Appointment? _nextWaitingToken;
    private Appointment? _selectedBookedAppointment;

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
        BookedAppointments = new ObservableCollection<Appointment>();
        ReceptionistSummaries = new ObservableCollection<ReceptionistRevenueSummary>();

        RefreshCommand = new AsyncRelayCommand(() => LoadSummaryAsync(waitForLock: true));
        OpenSaleSummaryCommand = new RelayCommand(() => _navigationService.NavigateTo<SaleSummaryViewModel>());
        OpenPosCommand = new RelayCommand(() => _navigationService.NavigateTo<InvoiceViewModel>());
        OpenBookTokenCommand = new RelayCommand(() =>
            _navigationService.NavigateTo<AppointmentFormViewModel>(vm => _ = vm.InitializeAsync(false, DateTime.Today)));
        OpenTokensCommand = new AsyncRelayCommand(OpenBookedAppointmentsTabAsync);
        OpenInventoryCommand = new RelayCommand(() => _navigationService.NavigateTo<InventoryViewModel>());
        IssueWalkInTokenCommand = new AsyncRelayCommand(IssueWalkInTokenAsync);
        IssueBookedAppointmentTokenCommand = new AsyncRelayCommand<Appointment?>(IssueBookedAppointmentTokenAsync);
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
                await ApplyOptimisticQueueStatusAsync(appt, AppointmentStatus.InProgress);
                await _appointmentService.UpdateStatusAsync(appt.AppointmentId, AppointmentStatus.InProgress);
                await LoadSummaryAsync(waitForLock: true);
            }
        });
        CompleteTokenCommand = new AsyncRelayCommand<Appointment?>(async appt =>
        {
            if (appt is not null)
            {
                await ApplyOptimisticQueueStatusAsync(appt, AppointmentStatus.Completed);
                await _appointmentService.UpdateStatusAsync(appt.AppointmentId, AppointmentStatus.Completed);
                await LoadSummaryAsync(waitForLock: true);
            }
        });

        _ = LoadSummaryAsync();
    }

    public ObservableCollection<Appointment> TodaysQueue { get; }
    public ObservableCollection<Appointment> BookedAppointments { get; }
    public ObservableCollection<ReceptionistRevenueSummary> ReceptionistSummaries { get; }

    public int SelectedQueueTabIndex
    {
        get => _selectedQueueTabIndex;
        set => SetProperty(ref _selectedQueueTabIndex, value);
    }

    public Appointment? SelectedBookedAppointment
    {
        get => _selectedBookedAppointment;
        set => SetProperty(ref _selectedBookedAppointment, value);
    }

    public bool HasNoBookedAppointments => BookedAppointments.Count == 0;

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
    public ICommand IssueBookedAppointmentTokenCommand { get; }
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
            await LoadSummaryAsync(waitForLock: true);
        }
    }

    private async Task OpenBookedAppointmentsTabAsync()
    {
        await LoadSummaryAsync(waitForLock: true);
        await Dispatcher.UIThread.InvokeAsync(() => SelectedQueueTabIndex = 1);
    }

    private async Task IssueBookedAppointmentTokenAsync(Appointment? appt)
    {
        var target = appt ?? SelectedBookedAppointment;
        if (target is null) return;

        var result = await _appointmentService.IssueAppointmentTokenAsync(target.AppointmentId);
        if (result.Success && result.Data is not null)
        {
            var clinic = await _billingService.GetClinicProfileAsync();
            await ReceiptPrintHelper.ShowTokenSlipAsync(result.Data, clinic);
            await LoadSummaryAsync(waitForLock: true);
            await Dispatcher.UIThread.InvokeAsync(() => SelectedQueueTabIndex = 0);
        }
    }

    public Task RefreshBookedAppointmentsAsync() => LoadSummaryAsync(waitForLock: true);

    private static Appointment CloneWithStatus(Appointment src, AppointmentStatus status) => new()
    {
        AppointmentId = src.AppointmentId,
        PatientId = src.PatientId,
        DoctorId = src.DoctorId,
        AppointmentDate = src.AppointmentDate,
        AppointmentTime = src.AppointmentTime,
        TokenNumber = src.TokenNumber,
        Type = src.Type,
        Status = status,
        PatientName = src.PatientName,
        PatientPhone = src.PatientPhone,
        Notes = src.Notes,
        CreatedAt = src.CreatedAt,
        Patient = src.Patient,
        Doctor = src.Doctor
    };

    private async Task ApplyOptimisticQueueStatusAsync(Appointment appt, AppointmentStatus status)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var updated = CloneWithStatus(appt, status);
            var idx = TodaysQueue.IndexOf(appt);
            if (idx >= 0) TodaysQueue[idx] = updated;

            _currentToken = TodaysQueue.FirstOrDefault(a => a.Status == AppointmentStatus.InProgress);
            _nextWaitingToken = TodaysQueue
                .Where(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed)
                .OrderBy(a => a.AppointmentTime)
                .ThenBy(a => a.AppointmentId)
                .FirstOrDefault();
            PendingQueueCount = TodaysQueue.Count(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed or AppointmentStatus.InProgress);
            OnPropertyChanged(nameof(CurrentTokenNumber));
            OnPropertyChanged(nameof(CurrentTokenPatient));
            OnPropertyChanged(nameof(NextWaitingText));
        });
    }

    private async Task CallNextTokenAsync()
    {
        var prev = _currentToken;
        var next = _nextWaitingToken;

        // Optimistic real-time UI update using fresh cloned rows so DataGrid re-renders Status immediately
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (prev is not null)
            {
                var prevIdx = TodaysQueue.IndexOf(prev);
                if (prevIdx >= 0) TodaysQueue[prevIdx] = CloneWithStatus(prev, AppointmentStatus.Completed);
            }

            if (next is not null)
            {
                var nextIdx = TodaysQueue.IndexOf(next);
                if (nextIdx >= 0) TodaysQueue[nextIdx] = CloneWithStatus(next, AppointmentStatus.InProgress);
            }

            _currentToken = TodaysQueue.FirstOrDefault(a => a.Status == AppointmentStatus.InProgress);
            _nextWaitingToken = TodaysQueue
                .Where(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed)
                .OrderBy(a => a.AppointmentTime)
                .ThenBy(a => a.AppointmentId)
                .FirstOrDefault();
            PendingQueueCount = TodaysQueue.Count(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed or AppointmentStatus.InProgress);
            OnPropertyChanged(nameof(CurrentTokenNumber));
            OnPropertyChanged(nameof(CurrentTokenPatient));
            OnPropertyChanged(nameof(NextWaitingText));
        });

        try
        {
            if (prev is not null)
                await _appointmentService.UpdateStatusAsync(prev.AppointmentId, AppointmentStatus.Completed);

            if (next is not null)
                await _appointmentService.UpdateStatusAsync(next.AppointmentId, AppointmentStatus.InProgress);
        }
        finally
        {
            await LoadSummaryAsync(waitForLock: true);
        }
    }

    private async Task LoadSummaryAsync(bool waitForLock = false)
    {
        if (waitForLock)
            await _loadLock.WaitAsync();
        else if (!await _loadLock.WaitAsync(0))
            return;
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
                foreach (var a in today
                    .Where(a => !string.IsNullOrWhiteSpace(a.TokenNumber) && a.Status != AppointmentStatus.Cancelled)
                    .OrderByDescending(a => a.AppointmentTime)
                    .ThenByDescending(a => a.AppointmentId))
                    TodaysQueue.Add(a);

                BookedAppointments.Clear();
                foreach (var b in today.Where(a =>
                    string.IsNullOrWhiteSpace(a.TokenNumber) &&
                    a.Type != AppointmentType.WalkIn &&
                    a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed))
                {
                    BookedAppointments.Add(b);
                }
                SelectedBookedAppointment = BookedAppointments.FirstOrDefault();
                OnPropertyChanged(nameof(HasNoBookedAppointments));

                TodaysAppointmentCount = TodaysQueue.Count;
                PendingQueueCount = TodaysQueue.Count(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed or AppointmentStatus.InProgress);

                _currentToken = TodaysQueue.FirstOrDefault(a => a.Status == AppointmentStatus.InProgress);
                _nextWaitingToken = TodaysQueue
                    .Where(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed)
                    .OrderBy(a => a.AppointmentTime)
                    .ThenBy(a => a.AppointmentId)
                    .FirstOrDefault();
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
