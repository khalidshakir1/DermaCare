using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.Helpers;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;
using DermaCare.Data;
using Microsoft.EntityFrameworkCore;

namespace DermaCare.Avalonia.ViewModels.Settings;

public class SettingsViewModel : ViewModelBase
{
    private readonly IAdminService _adminService;
    private readonly ICurrentSession _session;
    private readonly PharmacyPosStore _posStore;
    private readonly DermaDbContext _db;

    private ClinicProfile _clinicProfile = new();
    private AppPosSettings _posSettings = new();
    private LicenseInfo _licenseInfo = new();
    private string _cloudServerUrl = "https://derma.devstackx.com";
    private string _cloudUsername = string.Empty;
    private string _cloudPassword = string.Empty;
    private string _cloudNewPassword = string.Empty;
    private bool _cloudMustChangePassword;
    private string _newUsername = string.Empty;
    private string _newFullName = string.Empty;
    private string _newPassword = string.Empty;
    private Role? _selectedRole;
    private User? _selectedUser;
    private User? _selectedPendingDoctor;

    private string _newServiceName = string.Empty;
    private decimal _newServicePrice;
    private string _newServiceCategory = "Consultation";
    private ServiceItem? _selectedService;
    private string _backupFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DermaCare", "backups");
    private string? _statusMessage;

    private readonly AsyncRelayCommand _toggleUserActiveCommand;
    private readonly AsyncRelayCommand _approveDoctorCommand;
    private readonly AsyncRelayCommand _rejectDoctorCommand;
    private readonly AsyncRelayCommand _updateServiceCommand;
    private readonly AsyncRelayCommand _toggleServiceActiveCommand;
    private readonly AsyncRelayCommand _deleteServiceCommand;

    public SettingsViewModel(IAdminService adminService, ICurrentSession session, PharmacyPosStore posStore, DermaDbContext db)
    {
        _adminService = adminService;
        _session = session;
        _posStore = posStore;
        _db = db;

        SearchMatchModes = Enum.GetValues<SearchMatchMode>();
        ReceiptTemplates = Enum.GetValues<ReceiptTemplateKind>();
        ReceptionistSeatOptions = new[] { 1, 2, 3 };
        _licenseInfo = _posStore.GetLicenseInfo();

        Roles = new ObservableCollection<Role>();
        Users = new ObservableCollection<User>();
        PendingDoctors = new ObservableCollection<User>();
        Services = new ObservableCollection<ServiceItem>();
        AuditLogs = new ObservableCollection<AuditLog>();

        SaveProfileCommand = new AsyncRelayCommand(SaveProfileAsync);
        ActivateLicenseCommand = new RelayCommand(() =>
        {
            if (!LicenseKeyHelper.TryValidateKey(
                    LicenseInfo.LicenseKey,
                    out int seats,
                    out bool pos,
                    out bool inv,
                    out bool app,
                    out bool rep,
                    out bool isOffline,
                    out DateTime? expUtc))
            {
                StatusMessage = "Invalid DevStackX license key. Contact DevStackX (0318-0474733).";
                return;
            }

            if (expUtc.HasValue && DateTime.UtcNow > expUtc.Value)
            {
                StatusMessage = $"This license key expired on {expUtc.Value:dd MMM yyyy}. Contact DevStackX (0318-0474733).";
                return;
            }

            LicenseInfo.IsActivated = true;
            LicenseInfo.LicenseKey = LicenseInfo.LicenseKey.Trim().ToUpperInvariant();
            LicenseInfo.MaxReceptionists = seats;
            LicenseInfo.EnablePos = pos;
            LicenseInfo.EnableInventory = inv;
            LicenseInfo.EnableAppointments = app;
            LicenseInfo.EnableReports = rep;
            LicenseInfo.IsOfflineOnly = isOffline;
            LicenseInfo.ExpiresUtc = expUtc;
            _posStore.SaveLicenseInfo(LicenseInfo);
            OnPropertyChanged(nameof(LicenseInfo));
            var modeText = isOffline ? "Offline Desktop Only" : "Online + Mobile";
            var expText = expUtc.HasValue ? expUtc.Value.ToString("dd MMM yyyy") : "Lifetime";
            StatusMessage = $"License activated! ({modeText}, {seats} Receptionist(s), Valid until: {expText}).";
        });
        ResetToTrialCommand = new RelayCommand(() =>
        {
            LicenseInfo.IsActivated = false;
            LicenseInfo.EnablePos = true;
            LicenseInfo.EnableInventory = true;
            LicenseInfo.EnableAppointments = true;
            LicenseInfo.EnableReports = true;
            LicenseInfo.MaxReceptionists = 3;
            _posStore.SaveLicenseInfo(LicenseInfo);
            OnPropertyChanged(nameof(LicenseInfo));
            StatusMessage = "Switched back to Trial Mode (all modules unlocked).";
        });
        ConnectCloudCommand = new AsyncRelayCommand(ConnectCloudAsync);
        ChangeCloudPasswordCommand = new AsyncRelayCommand(ChangeCloudPasswordAsync);
        ChangeUserPasswordCommand = new AsyncRelayCommand(ChangeUserPasswordAsync);
        SavePosSettingsCommand = new RelayCommand(() =>
        {
            _posStore.SaveSettings(PosSettings);
            StatusMessage = "POS & Receipt settings saved.";
        });
        CreateUserCommand = new AsyncRelayCommand(CreateUserAsync);
        _toggleUserActiveCommand = new AsyncRelayCommand(ToggleUserActiveAsync, () => SelectedUser is not null);
        _approveDoctorCommand = new AsyncRelayCommand(ApproveDoctorAsync, () => SelectedPendingDoctor is not null);
        _rejectDoctorCommand = new AsyncRelayCommand(RejectDoctorAsync, () => SelectedPendingDoctor is not null);
        AddServiceCommand = new AsyncRelayCommand(AddServiceAsync);
        _updateServiceCommand = new AsyncRelayCommand(UpdateServiceAsync, () => SelectedService is not null);
        _toggleServiceActiveCommand = new AsyncRelayCommand(ToggleServiceActiveAsync, () => SelectedService is not null);
        _deleteServiceCommand = new AsyncRelayCommand(DeleteServiceAsync, () => SelectedService is not null);
        BackupCommand = new AsyncRelayCommand(BackupAsync);
        OpenTodaysLogCommand = new RelayCommand(OpenTodaysLog);
        OpenLogsFolderCommand = new RelayCommand(OpenLogsFolder);

        _ = LoadAsync();
    }

    public ObservableCollection<Role> Roles { get; }
    public ObservableCollection<User> Users { get; }
    public ObservableCollection<User> PendingDoctors { get; }
    public ObservableCollection<ServiceItem> Services { get; }
    public ObservableCollection<AuditLog> AuditLogs { get; }

    public ClinicProfile ClinicProfile { get => _clinicProfile; set => SetProperty(ref _clinicProfile, value); }
    public AppPosSettings PosSettings { get => _posSettings; set => SetProperty(ref _posSettings, value); }
    public LicenseInfo LicenseInfo { get => _licenseInfo; set => SetProperty(ref _licenseInfo, value); }
    public int[] ReceptionistSeatOptions { get; }
    public ICommand ActivateLicenseCommand { get; }
    public ICommand ResetToTrialCommand { get; }
    public ICommand ConnectCloudCommand { get; }
    public ICommand ChangeCloudPasswordCommand { get; }
    public string CloudServerUrl { get => _cloudServerUrl; set => SetProperty(ref _cloudServerUrl, value); }
    public string CloudUsername { get => _cloudUsername; set => SetProperty(ref _cloudUsername, value); }
    public string CloudPassword { get => _cloudPassword; set => SetProperty(ref _cloudPassword, value); }
    public string CloudNewPassword { get => _cloudNewPassword; set => SetProperty(ref _cloudNewPassword, value); }
    public bool CloudMustChangePassword { get => _cloudMustChangePassword; set => SetProperty(ref _cloudMustChangePassword, value); }
    private string _changePasswordValue = string.Empty;
    public string ChangePasswordValue { get => _changePasswordValue; set => SetProperty(ref _changePasswordValue, value); }
    public ICommand ChangeUserPasswordCommand { get; }
    public System.Collections.Generic.IReadOnlyList<SearchMatchMode> SearchMatchModes { get; }
    public System.Collections.Generic.IReadOnlyList<ReceiptTemplateKind> ReceiptTemplates { get; }
    public string NewUsername { get => _newUsername; set => SetProperty(ref _newUsername, value); }
    public string NewFullName { get => _newFullName; set => SetProperty(ref _newFullName, value); }
    public string NewPassword { get => _newPassword; set => SetProperty(ref _newPassword, value); }
    public Role? SelectedRole { get => _selectedRole; set => SetProperty(ref _selectedRole, value); }

    public User? SelectedUser
    {
        get => _selectedUser;
        set
        {
            if (SetProperty(ref _selectedUser, value))
                _toggleUserActiveCommand.NotifyCanExecuteChanged();
        }
    }

    public User? SelectedPendingDoctor
    {
        get => _selectedPendingDoctor;
        set
        {
            if (SetProperty(ref _selectedPendingDoctor, value))
            {
                _approveDoctorCommand.NotifyCanExecuteChanged();
                _rejectDoctorCommand.NotifyCanExecuteChanged();
            }
        }
    }

    private bool _isLoadingSelectedService;

    public string NewServiceName
    {
        get => _newServiceName;
        set
        {
            if (SetProperty(ref _newServiceName, value) && !_isLoadingSelectedService && SelectedService is not null)
                SelectedService.ServiceName = value;
        }
    }

    public decimal NewServicePrice
    {
        get => _newServicePrice;
        set
        {
            if (SetProperty(ref _newServicePrice, value) && !_isLoadingSelectedService && SelectedService is not null)
                SelectedService.DefaultPrice = value;
        }
    }

    public string NewServiceCategory
    {
        get => _newServiceCategory;
        set
        {
            if (SetProperty(ref _newServiceCategory, value) && !_isLoadingSelectedService && SelectedService is not null)
                SelectedService.Category = value;
        }
    }

    public ServiceItem? SelectedService
    {
        get => _selectedService;
        set
        {
            if (SetProperty(ref _selectedService, value))
            {
                _updateServiceCommand.NotifyCanExecuteChanged();
                _toggleServiceActiveCommand.NotifyCanExecuteChanged();
                _deleteServiceCommand.NotifyCanExecuteChanged();
                if (value is not null)
                {
                    _isLoadingSelectedService = true;
                    try
                    {
                        NewServiceName = value.ServiceName;
                        NewServicePrice = value.DefaultPrice;
                        NewServiceCategory = value.Category;
                    }
                    finally
                    {
                        _isLoadingSelectedService = false;
                    }
                }
            }
        }
    }

    public string BackupFolder { get => _backupFolder; set => SetProperty(ref _backupFolder, value); }

    public string? StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public ICommand SaveProfileCommand { get; }
    public ICommand SavePosSettingsCommand { get; }
    public ICommand CreateUserCommand { get; }
    public ICommand ToggleUserActiveCommand => _toggleUserActiveCommand;
    public ICommand ApproveDoctorCommand => _approveDoctorCommand;
    public ICommand RejectDoctorCommand => _rejectDoctorCommand;
    public ICommand AddServiceCommand { get; }
    public ICommand UpdateServiceCommand => _updateServiceCommand;
    public ICommand ToggleServiceActiveCommand => _toggleServiceActiveCommand;
    public ICommand DeleteServiceCommand => _deleteServiceCommand;
    public ICommand BackupCommand { get; }
    public ICommand OpenTodaysLogCommand { get; }
    public ICommand OpenLogsFolderCommand { get; }
    public string LogsFolderPath => RetentionHelper.GetLogsDirectory();

    private async Task LoadAsync()
    {
        var profile = await _adminService.GetClinicProfileAsync();
        var posSettings = _posStore.GetSettings();
        var cloudCfg = _posStore.GetCloudConfig();
        CloudSyncClient.RestoreFromStore(_posStore);
        var roles = await _adminService.GetRolesAsync();
        var logs = await _adminService.GetRecentAuditLogsAsync();

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            ClinicProfile = profile;
            PosSettings = posSettings;
            if (!string.IsNullOrWhiteSpace(cloudCfg.ServerUrl))
                CloudServerUrl = cloudCfg.ServerUrl;
            if (!string.IsNullOrWhiteSpace(cloudCfg.Username))
                CloudUsername = cloudCfg.Username;
            if (!string.IsNullOrWhiteSpace(cloudCfg.Password))
                CloudPassword = cloudCfg.Password;
            Roles.Clear();
            foreach (var r in roles) Roles.Add(r);
            SelectedRole = Roles.FirstOrDefault();

            AuditLogs.Clear();
            foreach (var log in logs) AuditLogs.Add(log);
        });

        await RefreshUsersAsync();
        await RefreshServicesAsync();
    }

    private async Task RefreshUsersAsync()
    {
        var users = await _adminService.GetUsersAsync();
        var pending = await _adminService.GetPendingDoctorsAsync();

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Users.Clear();
            foreach (var u in users) Users.Add(u);

            PendingDoctors.Clear();
            foreach (var p in pending) PendingDoctors.Add(p);
        });
    }

    private async Task RefreshServicesAsync()
    {
        var services = await _adminService.GetAllServicesAsync();
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Services.Clear();
            foreach (var s in services) Services.Add(s);
        });
    }

    private async Task SaveProfileAsync()
    {
        var result = await _adminService.SaveClinicProfileAsync(ClinicProfile);
        if (result.Success)
        {
            LicenseInfo.IsClinicSetupComplete = true;
            _posStore.SaveLicenseInfo(LicenseInfo);
            CloudSyncClient.NotifyDataChanged("clinic-profile");
        }
        StatusMessage = result.Success ? "Clinic profile saved." : result.ErrorMessage;
    }

    private async Task CreateUserAsync()
    {
        if (SelectedRole is null) return;

        if (LicenseInfo.IsActivated &&
            SelectedRole.RoleName.Equals("Receptionist", StringComparison.OrdinalIgnoreCase))
        {
            var activeReceptionists = Users.Count(u => u.IsActive && u.Role?.RoleName.Equals("Receptionist", StringComparison.OrdinalIgnoreCase) == true);
            if (activeReceptionists >= LicenseInfo.MaxReceptionists)
            {
                StatusMessage = $"License limit reached: maximum {LicenseInfo.MaxReceptionists} active Receptionist(s) allowed.";
                return;
            }
        }

        var result = await _adminService.CreateUserAsync(NewUsername, NewFullName, NewPassword, SelectedRole.RoleId);
        if (!result.Success)
        {
            StatusMessage = result.ErrorMessage;
            return;
        }

        NewUsername = string.Empty;
        NewFullName = string.Empty;
        NewPassword = string.Empty;
        StatusMessage = "User created.";
        await RefreshUsersAsync();
    }

    private async Task ToggleUserActiveAsync()
    {
        if (SelectedUser is null) return;
        await _adminService.ToggleUserActiveAsync(SelectedUser.UserId);
        await RefreshUsersAsync();
    }

    private async Task ApproveDoctorAsync()
    {
        if (SelectedPendingDoctor is null) return;
        var adminId = _session.CurrentUser?.UserId ?? 0;
        var result = await _adminService.ApproveDoctorAsync(SelectedPendingDoctor.UserId, adminId);
        StatusMessage = result.Success ? $"Approved Dr. {SelectedPendingDoctor.FullName}." : result.ErrorMessage;
        await RefreshUsersAsync();
    }

    private async Task RejectDoctorAsync()
    {
        if (SelectedPendingDoctor is null) return;
        var adminId = _session.CurrentUser?.UserId ?? 0;
        var result = await _adminService.RejectDoctorAsync(SelectedPendingDoctor.UserId, adminId);
        StatusMessage = result.Success ? $"Rejected registration for {SelectedPendingDoctor.FullName}." : result.ErrorMessage;
        await RefreshUsersAsync();
    }

    private async Task AddServiceAsync()
    {
        var result = await _adminService.AddServiceAsync(NewServiceName, NewServicePrice, NewServiceCategory);
        if (!result.Success)
        {
            StatusMessage = result.ErrorMessage;
            return;
        }

        NewServiceName = string.Empty;
        NewServicePrice = 0;
        StatusMessage = "Service added.";
        await RefreshServicesAsync();
    }

    private async Task UpdateServiceAsync()
    {
        if (SelectedService is null) return;
        var targetId = SelectedService.ServiceId;
        SelectedService.ServiceName = NewServiceName;
        SelectedService.DefaultPrice = NewServicePrice;
        SelectedService.Category = NewServiceCategory;
        var result = await _adminService.UpdateServiceAsync(SelectedService);
        StatusMessage = result.Success ? $"Updated '{result.Data?.ServiceName}' (Rs. {result.Data?.DefaultPrice:N0})." : result.ErrorMessage;
        await RefreshServicesAsync();
        SelectedService = Services.FirstOrDefault(s => s.ServiceId == targetId);
    }

    private async Task ToggleServiceActiveAsync()
    {
        if (SelectedService is null) return;
        await _adminService.ToggleServiceActiveAsync(SelectedService.ServiceId);
        StatusMessage = $"Toggled status for '{SelectedService.ServiceName}'.";
        await RefreshServicesAsync();
    }

    private async Task DeleteServiceAsync()
    {
        if (SelectedService is null) return;
        var result = await _adminService.DeleteServiceAsync(SelectedService.ServiceId);
        StatusMessage = result.Success ? "Service removed / deactivated." : result.ErrorMessage;
        SelectedService = null;
        NewServiceName = string.Empty;
        NewServicePrice = 0;
        await RefreshServicesAsync();
    }

    private async Task BackupAsync()
    {
        try
        {
            var sqlitePath = Helpers.DatabaseInitializer.GetSqliteDatabasePath();
            if (File.Exists(sqlitePath))
            {
                Directory.CreateDirectory(BackupFolder);
                var dest = Path.Combine(BackupFolder, $"dermacare-backup-{DateTime.Now:yyyyMMdd-HHmmss}.db");
                File.Copy(sqlitePath, dest, overwrite: true);

                var (deleted, retained) = RetentionHelper.CleanupOldFiles(
                    BackupFolder,
                    RetentionHelper.DefaultRetentionDays,
                    f => f.Name.StartsWith("dermacare-backup-", StringComparison.OrdinalIgnoreCase) &&
                         f.Extension.Equals(".db", StringComparison.OrdinalIgnoreCase),
                    excludeFullPath: sqlitePath);

                Serilog.Log.Information(
                    "[Backup] Saved {Dest}; 10-day retention cleanup: deleted={Deleted}, retained={Retained}",
                    dest, deleted, retained);

                StatusMessage = $"SQLite backup saved: {dest} (10d retention: {retained} kept, {deleted} old removed)";
                return;
            }

            var result = await _adminService.BackupDatabaseAsync(BackupFolder);
            StatusMessage = result.Success ? $"Backup saved: {result.Data}" : result.ErrorMessage;
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "[Backup] Database backup failed.");
            StatusMessage = $"Backup failed: {ex.Message}";
        }
    }

    private void OpenTodaysLog()
    {
        try
        {
            Serilog.Log.Information("[Diagnostics] Opening today's diagnostic log file.");
            var logPath = RetentionHelper.GetTodaysLogPath();
            if (!File.Exists(logPath))
                File.WriteAllText(logPath, string.Empty);

            Process.Start(new ProcessStartInfo(logPath) { UseShellExecute = true });
            StatusMessage = $"Opened today's log: {logPath}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not open log file: {ex.Message} (Path: {RetentionHelper.GetTodaysLogPath()})";
        }
    }

    private void OpenLogsFolder()
    {
        try
        {
            var dir = RetentionHelper.GetLogsDirectory();
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
            StatusMessage = $"Opened logs folder: {dir}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not open logs folder: {ex.Message}";
        }
    }

    private async Task ConnectCloudAsync()
    {
        if (string.IsNullOrWhiteSpace(CloudUsername) || string.IsNullOrWhiteSpace(CloudPassword))
        {
            StatusMessage = "Enter Cloud Username and Password provided by DevStackX.";
            return;
        }

        var res = await CloudSyncClient.LoginAsync(CloudServerUrl, CloudUsername, CloudPassword);
        if (!res.Success)
        {
            if (res.IsPaused)
            {
                LicenseInfo.IsActivated = true;
                LicenseInfo.EnablePos = false;
                LicenseInfo.EnableInventory = false;
                LicenseInfo.EnableAppointments = false;
                LicenseInfo.EnableReports = false;
                _posStore.SaveLicenseInfo(LicenseInfo);
            }
            StatusMessage = res.ErrorMessage;
            return;
        }

        if (!string.IsNullOrWhiteSpace(res.LicenseKey) &&
            LicenseKeyHelper.TryValidateKey(res.LicenseKey, out int seats, out bool pos, out bool inv, out bool app, out bool rep))
        {
            LicenseInfo.IsActivated = true;
            LicenseInfo.LicenseKey = res.LicenseKey;
            LicenseInfo.MaxReceptionists = seats;
            LicenseInfo.EnablePos = pos;
            LicenseInfo.EnableInventory = inv;
            LicenseInfo.EnableAppointments = app;
            LicenseInfo.EnableReports = rep;
            _posStore.SaveLicenseInfo(LicenseInfo);
            OnPropertyChanged(nameof(LicenseInfo));
        }

        CloudSyncClient.SaveSessionToStore(_posStore, CloudSyncClient.ActiveServerUrl, CloudUsername, CloudPassword, res.Token);
        CloudSyncClient.NotifyDataChanged("cloud-connected");

        CloudMustChangePassword = res.MustChangePassword;
        StatusMessage = res.MustChangePassword
            ? "Connected! First login detected — please set your new Cloud password below."
            : $"Connected to {CloudSyncClient.ActiveServerUrl}! Go to Reports -> Sync to Mobile / Cloud to push data.";
    }

    private async Task ChangeCloudPasswordAsync()
    {
        if (string.IsNullOrWhiteSpace(CloudSyncClient.ActiveToken))
        {
            StatusMessage = "Connect to Cloud first.";
            return;
        }

        var res = await CloudSyncClient.ChangePasswordAsync(CloudServerUrl, CloudSyncClient.ActiveToken, CloudNewPassword);
        if (!res.Success)
        {
            StatusMessage = res.ErrorMessage;
            return;
        }

        CloudPassword = CloudNewPassword;
        CloudNewPassword = string.Empty;
        CloudMustChangePassword = false;
        CloudSyncClient.SaveSessionToStore(_posStore, CloudSyncClient.ActiveServerUrl, CloudUsername, CloudPassword, CloudSyncClient.ActiveToken);
        StatusMessage = "Cloud password updated! Account is now secured.";
    }

    private async Task ChangeUserPasswordAsync()
    {
        if (string.IsNullOrWhiteSpace(ChangePasswordValue) || ChangePasswordValue.Length < 6)
        {
            StatusMessage = "New password must be at least 6 characters.";
            return;
        }

        var targetId = SelectedUser?.UserId ?? _session.CurrentUser?.UserId ?? 0;
        var user = await _db.Users.FirstOrDefaultAsync(u => u.UserId == targetId);
        if (user is null)
        {
            StatusMessage = "Select a user from the table or sign in first.";
            return;
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(ChangePasswordValue);
        await _db.SaveChangesAsync();
        ChangePasswordValue = string.Empty;
        StatusMessage = $"Password updated for '{user.Username}'.";
    }
}
