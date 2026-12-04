using System;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.Helpers;
using DermaCare.Avalonia.ViewModels.Appointments;
using DermaCare.Avalonia.ViewModels.Auth;
using DermaCare.Avalonia.ViewModels.Billing;
using DermaCare.Avalonia.ViewModels.Doctors;
using DermaCare.Avalonia.ViewModels.Inventory;
using DermaCare.Avalonia.ViewModels.Patients;
using DermaCare.Avalonia.ViewModels.Reports;
using DermaCare.Avalonia.ViewModels.Settings;
using DermaCare.Core.Interfaces;

namespace DermaCare.Avalonia.ViewModels;

public class MainViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly ICurrentSession _session;
    private readonly IAuthService _authService;
    private readonly PharmacyPosStore _posStore;
    private readonly PosDraftState _posDraftState;
    private readonly CloudAutoSyncManager _autoSync;
    private string _pageTitle = "Sign In";
    private bool _isDarkTheme;
    private string? _toastMessage;

    public MainViewModel(
        INavigationService navigationService,
        ICurrentSession session,
        IAuthService authService,
        PharmacyPosStore posStore,
        PosDraftState posDraftState,
        CloudAutoSyncManager autoSync)
    {
        _navigationService = navigationService;
        _session = session;
        _authService = authService;
        _posStore = posStore;
        _posDraftState = posDraftState;
        _autoSync = autoSync;

        _navigationService.CurrentViewChanged += () => OnPropertyChanged(nameof(CurrentView));
        _session.SessionChanged += OnSessionChanged;
        _autoSync.StatusChanged += () => Dispatcher.UIThread.Post(() =>
        {
            OnPropertyChanged(nameof(CloudSyncStatusText));
            OnPropertyChanged(nameof(CloudSyncStatusForeground));
        });

        NavigateDashboardCommand = new RelayCommand(() =>
        {
            PageTitle = "Dashboard";
            _navigationService.NavigateTo<DashboardViewModel>();
        });

        NavigatePatientsCommand = new RelayCommand(() =>
        {
            PageTitle = "Patients";
            _navigationService.NavigateTo<PatientListViewModel>();
        });

        NavigateDoctorsCommand = new RelayCommand(() =>
        {
            PageTitle = "Doctors";
            _navigationService.NavigateTo<DoctorListViewModel>();
        });

        NavigateAppointmentsCommand = new RelayCommand(() =>
        {
            PageTitle = "Appointments";
            _navigationService.NavigateTo<AppointmentCalendarViewModel>();
        });

        NavigateTokensCommand = new RelayCommand(() =>
        {
            PageTitle = "Tokens";
            _navigationService.NavigateTo<TokenViewModel>();
        });

        NavigateBillingCommand = new RelayCommand(() =>
        {
            PageTitle = "Billing & Invoices";
            _navigationService.NavigateTo<InvoiceViewModel>();
        });

        NavigateInventoryCommand = new RelayCommand(() =>
        {
            PageTitle = "Medicine Inventory";
            _navigationService.NavigateTo<InventoryViewModel>();
        });

        NavigateSaleSummaryCommand = new RelayCommand(() =>
        {
            PageTitle = "Sale Summary";
            _navigationService.NavigateTo<SaleSummaryViewModel>();
        });

        NavigateReportsCommand = new RelayCommand(() =>
        {
            PageTitle = "Reports & Analytics";
            _navigationService.NavigateTo<ReportsViewModel>();
        });

        NavigateSettingsCommand = new RelayCommand(() =>
        {
            PageTitle = "Settings & Administration";
            _navigationService.NavigateTo<SettingsViewModel>();
        });

        QuickNewPatientCommand = new RelayCommand(() =>
        {
            if (!IsAuthenticated) return;
            PageTitle = "New Patient";
            _navigationService.NavigateTo<PatientFormViewModel>(vm => vm.Initialize(null));
        });

        QuickBookAppointmentCommand = new RelayCommand(() =>
        {
            if (!IsAuthenticated) return;
            PageTitle = "Book Appointment";
            _navigationService.NavigateTo<AppointmentFormViewModel>(vm => _ = vm.InitializeAsync(false, DateTime.Today));
        });

        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        LogoutCommand = new RelayCommand(Logout);

        _navigationService.NavigateTo<LoginViewModel>();
    }

    public ViewModelBase? CurrentView => _navigationService.CurrentView;

    public string PageTitle
    {
        get => _pageTitle;
        set => SetProperty(ref _pageTitle, value);
    }

    public bool IsAuthenticated => _session.IsAuthenticated;
    public bool IsAdmin => _session.IsAdmin;
    public bool IsDoctor => _session.IsDoctor;
    public bool IsReceptionist => _session.IsReceptionist;
    private LicenseInfo ActiveLicense => _posStore.GetLicenseInfo();
    public bool CanAccessDoctors => _session.IsAdmin;
    public bool CanAccessReports => _session.IsAdmin && (!ActiveLicense.IsActivated || ActiveLicense.EnableReports);
    public bool CanAccessSaleSummary => _session.IsAdmin && (!ActiveLicense.IsActivated || ActiveLicense.EnableReports);
    public bool CanAccessSettings => _session.IsAdmin;
    public bool CanAccessBilling => _session.IsAuthenticated && (!ActiveLicense.IsActivated || ActiveLicense.EnablePos);
    public bool CanAccessInventory => _session.IsAuthenticated && (!ActiveLicense.IsActivated || ActiveLicense.EnableInventory);
    public string RoleBadgeText => _session.IsAdmin ? "ADMIN / DR" : "RECEPTIONIST";
    public IBrush RoleBadgeBrush => SolidColorBrush.Parse(_session.IsAdmin ? "#1565C0" : "#2E7D32");
    public string CurrentUserDisplay => _session.CurrentUser?.FullName ?? string.Empty;

    public string? ToastMessage
    {
        get => _toastMessage;
        private set
        {
            if (SetProperty(ref _toastMessage, value))
                OnPropertyChanged(nameof(HasToast));
        }
    }

    public bool HasToast => !string.IsNullOrWhiteSpace(ToastMessage);
    public string CloudSyncStatusText => $"Cloud: {_autoSync.StatusText}";
    public IBrush CloudSyncStatusForeground => SolidColorBrush.Parse(
        _autoSync.IsSyncError ? "#D32F2F"
        : _autoSync.StatusText.StartsWith("Synced", StringComparison.OrdinalIgnoreCase) ? "#00796B"
        : "#EF6C00");

    public ICommand NavigateDashboardCommand { get; }
    public ICommand NavigatePatientsCommand { get; }
    public ICommand NavigateDoctorsCommand { get; }
    public ICommand NavigateAppointmentsCommand { get; }
    public ICommand NavigateTokensCommand { get; }
    public ICommand NavigateBillingCommand { get; }
    public ICommand NavigateInventoryCommand { get; }
    public ICommand NavigateSaleSummaryCommand { get; }
    public ICommand NavigateReportsCommand { get; }
    public ICommand NavigateSettingsCommand { get; }
    public ICommand QuickNewPatientCommand { get; }
    public ICommand QuickBookAppointmentCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand LogoutCommand { get; }

    private void OnSessionChanged()
    {
        OnPropertyChanged(nameof(IsAuthenticated));
        OnPropertyChanged(nameof(IsAdmin));
        OnPropertyChanged(nameof(IsDoctor));
        OnPropertyChanged(nameof(IsReceptionist));
        OnPropertyChanged(nameof(CanAccessDoctors));
        OnPropertyChanged(nameof(CanAccessReports));
        OnPropertyChanged(nameof(CanAccessSaleSummary));
        OnPropertyChanged(nameof(CanAccessSettings));
        OnPropertyChanged(nameof(CanAccessBilling));
        OnPropertyChanged(nameof(CanAccessInventory));
        OnPropertyChanged(nameof(RoleBadgeText));
        OnPropertyChanged(nameof(RoleBadgeBrush));
        OnPropertyChanged(nameof(CurrentUserDisplay));

        if (_session.IsAuthenticated)
        {
            PageTitle = "Dashboard";
            ShowToast($"Welcome back, {_session.CurrentUser?.FullName}!");
        }
    }

    private void ShowPendingPortToast(string screenName)
    {
        PageTitle = screenName;
        ShowToast($"{screenName} view will be ported in a later phase.");
    }

    private void ShowToast(string message)
    {
        ToastMessage = message;
        _ = ClearToastAfterDelayAsync(message);
    }

    private async Task ClearToastAfterDelayAsync(string message)
    {
        await Task.Delay(TimeSpan.FromSeconds(3));
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (ToastMessage == message)
                ToastMessage = null;
        });
    }

    private void ToggleTheme()
    {
        _isDarkTheme = !_isDarkTheme;
        if (Application.Current is not null)
        {
            Application.Current.RequestedThemeVariant = _isDarkTheme
                ? ThemeVariant.Dark
                : ThemeVariant.Light;
        }
    }

    private void Logout()
    {
        _ = FlushAndLogoutAsync();
    }

    private async Task FlushAndLogoutAsync()
    {
        await _autoSync.FlushAsync(TimeSpan.FromSeconds(3));
        _posDraftState.ClearAll();
        _authService.Logout();
        PageTitle = "Sign In";
        _navigationService.NavigateTo<LoginViewModel>();
    }
}
