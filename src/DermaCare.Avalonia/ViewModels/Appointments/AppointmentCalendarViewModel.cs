using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.Helpers;
using DermaCare.Avalonia.ViewModels.Billing;
using DermaCare.Avalonia.ViewModels.MedicalRecords;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.ViewModels.Appointments;

public class AppointmentCalendarViewModel : ViewModelBase
{
    private readonly IAppointmentService _appointmentService;
    private readonly IDoctorService _doctorService;
    private readonly IBillingService _billingService;
    private readonly INavigationService _navigationService;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private DateTime _selectedDate = DateTime.Today;
    private Appointment? _selectedAppointment;
    private string _cancellationReason = string.Empty;
    private DateTime _historyFromDate = DateTime.Today.AddDays(-7);
    private DateTime _historyToDate = DateTime.Today;
    private int _totalTokensIssued;
    private int _completedTokensCount;

    private readonly AsyncRelayCommand _printTokenCommand;
    private readonly AsyncRelayCommand _confirmCommand;
    private readonly AsyncRelayCommand _startVisitCommand;
    private readonly AsyncRelayCommand _completeCommand;
    private readonly RelayCommand _openConsultationCommand;
    private readonly RelayCommand _generateBillCommand;
    private readonly AsyncRelayCommand _cancelAppointmentCommand;

    public AppointmentCalendarViewModel(
        IAppointmentService appointmentService,
        IDoctorService doctorService,
        IBillingService billingService,
        INavigationService navigationService)
    {
        _appointmentService = appointmentService;
        _doctorService = doctorService;
        _billingService = billingService;
        _navigationService = navigationService;

        Appointments = new ObservableCollection<Appointment>();
        TokenHistory = new ObservableCollection<Appointment>();

        RefreshCommand = new AsyncRelayCommand(LoadAppointmentsAsync);
        FilterTokenHistoryCommand = new AsyncRelayCommand(LoadTokenHistoryAsync);
        _printTokenCommand = new AsyncRelayCommand(PrintSelectedTokenAsync, () => SelectedAppointment is not null);
        NewAppointmentCommand = new RelayCommand(() =>
            _navigationService.NavigateTo<AppointmentFormViewModel>(vm => _ = vm.InitializeAsync(isWalkIn: false, SelectedDate)));
        WalkInCommand = new AsyncRelayCommand(IssueQuickWalkInTokenAsync);
        _confirmCommand = new AsyncRelayCommand(
            () => ChangeStatusAsync(AppointmentStatus.Confirmed),
            () => SelectedAppointment is { Status: AppointmentStatus.Scheduled });
        _startVisitCommand = new AsyncRelayCommand(
            () => ChangeStatusAsync(AppointmentStatus.InProgress),
            () => SelectedAppointment is { Status: AppointmentStatus.Scheduled or AppointmentStatus.Confirmed });
        _completeCommand = new AsyncRelayCommand(
            () => ChangeStatusAsync(AppointmentStatus.Completed),
            () => SelectedAppointment is { Status: AppointmentStatus.InProgress });
        _openConsultationCommand = new RelayCommand(
            () => _navigationService.NavigateTo<ConsultationViewModel>(vm => vm.Initialize(SelectedAppointment!)),
            () => SelectedAppointment is { Status: AppointmentStatus.InProgress or AppointmentStatus.Completed });
        _generateBillCommand = new RelayCommand(
            () => _navigationService.NavigateTo<InvoiceViewModel>(vm => vm.PreselectCustomer(SelectedAppointment!.DisplayPatientName, SelectedAppointment.PatientId)),
            () => SelectedAppointment is not null);
        _cancelAppointmentCommand = new AsyncRelayCommand(
            () => ChangeStatusAsync(AppointmentStatus.Cancelled, CancellationReason),
            () => SelectedAppointment is not null && SelectedAppointment.Status != AppointmentStatus.Cancelled);

        _ = InitializeAsync();
    }

    public ObservableCollection<Appointment> Appointments { get; }
    public ObservableCollection<Appointment> TokenHistory { get; }

    public DateTime HistoryFromDate { get => _historyFromDate; set => SetProperty(ref _historyFromDate, value); }
    public DateTime HistoryToDate { get => _historyToDate; set => SetProperty(ref _historyToDate, value); }
    public int TotalTokensIssued { get => _totalTokensIssued; private set => SetProperty(ref _totalTokensIssued, value); }
    public int CompletedTokensCount { get => _completedTokensCount; private set => SetProperty(ref _completedTokensCount, value); }

    public DateTime SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (SetProperty(ref _selectedDate, value))
                _ = LoadAppointmentsAsync();
        }
    }

    public Appointment? SelectedAppointment
    {
        get => _selectedAppointment;
        set
        {
            if (SetProperty(ref _selectedAppointment, value))
                NotifySelectionCommands();
        }
    }

    public string CancellationReason
    {
        get => _cancellationReason;
        set => SetProperty(ref _cancellationReason, value);
    }

    public ICommand RefreshCommand { get; }
    public ICommand FilterTokenHistoryCommand { get; }
    public ICommand PrintTokenCommand => _printTokenCommand;
    public ICommand NewAppointmentCommand { get; }
    public ICommand WalkInCommand { get; }
    public ICommand ConfirmCommand => _confirmCommand;
    public ICommand StartVisitCommand => _startVisitCommand;
    public ICommand CompleteCommand => _completeCommand;
    public ICommand OpenConsultationCommand => _openConsultationCommand;
    public ICommand GenerateBillCommand => _generateBillCommand;
    public ICommand CancelAppointmentCommand => _cancelAppointmentCommand;

    private void NotifySelectionCommands()
    {
        _printTokenCommand.NotifyCanExecuteChanged();
        _confirmCommand.NotifyCanExecuteChanged();
        _startVisitCommand.NotifyCanExecuteChanged();
        _completeCommand.NotifyCanExecuteChanged();
        _openConsultationCommand.NotifyCanExecuteChanged();
        _generateBillCommand.NotifyCanExecuteChanged();
        _cancelAppointmentCommand.NotifyCanExecuteChanged();
    }

    private async Task InitializeAsync()
    {
        await LoadAppointmentsAsync();
        await LoadTokenHistoryAsync();
    }

    public async Task LoadAppointmentsAsync()
    {
        if (!await _loadLock.WaitAsync(0)) return;
        try
        {
            var items = await _appointmentService.GetByDateAsync(SelectedDate);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Appointments.Clear();
                foreach (var a in items)
                    Appointments.Add(a);
            });
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private async Task IssueQuickWalkInTokenAsync()
    {
        var doctors = await _doctorService.GetAllActiveAsync();
        var doc = doctors.FirstOrDefault();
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
            SelectedDate = DateTime.Today;
            await LoadAppointmentsAsync();
            await LoadTokenHistoryAsync();
        }
    }

    public async Task LoadTokenHistoryAsync()
    {
        var history = await _appointmentService.GetTokenHistoryAsync(HistoryFromDate, HistoryToDate);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            TokenHistory.Clear();
            foreach (var item in history)
                TokenHistory.Add(item);
            TotalTokensIssued = TokenHistory.Count;
            CompletedTokensCount = TokenHistory.Count(a => a.Status == AppointmentStatus.Completed);
        });
    }

    private async Task PrintSelectedTokenAsync()
    {
        if (SelectedAppointment is null) return;
        var clinic = await _billingService.GetClinicProfileAsync();
        await ReceiptPrintHelper.ShowTokenSlipAsync(SelectedAppointment, clinic);
    }

    private async Task ChangeStatusAsync(AppointmentStatus status, string? reason = null)
    {
        if (SelectedAppointment is null) return;
        await _appointmentService.UpdateStatusAsync(SelectedAppointment.AppointmentId, status, reason);
        CloudSyncClient.NotifyDataChanged("appointment-status");
        CancellationReason = string.Empty;
        await LoadAppointmentsAsync();
    }
}
