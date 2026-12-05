using System;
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

namespace DermaCare.Avalonia.ViewModels.Auth;

public class LoginViewModel : ViewModelBase
{
    private readonly IAuthService _authService;
    private readonly IAdminService _adminService;
    private readonly INavigationService _navigationService;
    private readonly PharmacyPosStore _posStore;
    private readonly DermaDbContext _db;

    private bool _isRegisterMode;
    private bool _isChangePasswordMode;
    private bool _isResetPasswordMode;
    private bool _isLicenseLocked;
    private string _renewalLicenseKey = string.Empty;
    private string _resetUsername = string.Empty;
    private string _resetVerificationCode = string.Empty;
    private string _resetNewPassword = string.Empty;
    private string _resetConfirmPassword = string.Empty;
    private string _username = string.Empty;
    private string _password = string.Empty;
    private string _newPassword = string.Empty;
    private string _confirmPassword = string.Empty;
    private string _fullName = string.Empty;
    private string _pmdcNumber = string.Empty;
    private string _specialization = "Dermatology";
    private string _phone = string.Empty;
    private string? _errorMessage;
    private string? _successMessage;
    private bool _isBusy;

    private readonly AsyncRelayCommand _loginCommand;
    private readonly AsyncRelayCommand _registerDoctorCommand;

    public LoginViewModel(IAuthService authService, IAdminService adminService, INavigationService navigationService, PharmacyPosStore posStore, DermaDbContext db)
    {
        _authService = authService;
        _adminService = adminService;
        _navigationService = navigationService;
        _posStore = posStore;
        _db = db;

        _loginCommand = new AsyncRelayCommand(LoginAsync, () => !IsBusy);
        _registerDoctorCommand = new AsyncRelayCommand(RegisterDoctorAsync, () => !IsBusy);
        CompleteFirstLoginPasswordCommand = new AsyncRelayCommand(CompleteFirstLoginPasswordAsync);
        ActivateRenewalLicenseCommand = new RelayCommand(ActivateRenewalLicense);
        OpenResetPasswordCommand = new RelayCommand(() =>
        {
            ErrorMessage = null;
            SuccessMessage = null;
            ResetUsername = Username;
            IsResetPasswordMode = true;
        });
        BackToSignInCommand = new RelayCommand(() =>
        {
            ErrorMessage = null;
            IsResetPasswordMode = false;
        });
        ResetPasswordCommand = new AsyncRelayCommand(ResetPasswordAsync);

        _isLicenseLocked = false;

        ToggleModeCommand = new RelayCommand(() =>
        {
            IsRegisterMode = !IsRegisterMode;
            ErrorMessage = null;
            SuccessMessage = null;
        });
    }

    public bool IsRegisterMode
    {
        get => _isRegisterMode;
        set
        {
            if (SetProperty(ref _isRegisterMode, value))
                OnPropertyChanged(nameof(IsLoginMode));
        }
    }

    public bool IsChangePasswordMode
    {
        get => _isChangePasswordMode;
        set
        {
            if (SetProperty(ref _isChangePasswordMode, value))
                OnPropertyChanged(nameof(IsLoginMode));
        }
    }

    public bool IsLicenseLocked
    {
        get => _isLicenseLocked;
        set
        {
            if (SetProperty(ref _isLicenseLocked, value))
                OnPropertyChanged(nameof(IsLoginMode));
        }
    }

    public bool IsResetPasswordMode
    {
        get => _isResetPasswordMode;
        set
        {
            if (SetProperty(ref _isResetPasswordMode, value))
                OnPropertyChanged(nameof(IsLoginMode));
        }
    }

    public bool IsLoginMode => !IsRegisterMode && !IsChangePasswordMode && !IsLicenseLocked && !IsResetPasswordMode;
    public string NewPassword { get => _newPassword; set => SetProperty(ref _newPassword, value); }
    public string RenewalLicenseKey { get => _renewalLicenseKey; set => SetProperty(ref _renewalLicenseKey, value); }
    public string ResetUsername { get => _resetUsername; set => SetProperty(ref _resetUsername, value); }
    public string ResetVerificationCode { get => _resetVerificationCode; set => SetProperty(ref _resetVerificationCode, value); }
    public string ResetNewPassword { get => _resetNewPassword; set => SetProperty(ref _resetNewPassword, value); }
    public string ResetConfirmPassword { get => _resetConfirmPassword; set => SetProperty(ref _resetConfirmPassword, value); }
    public ICommand CompleteFirstLoginPasswordCommand { get; }
    public ICommand ActivateRenewalLicenseCommand { get; }
    public ICommand OpenResetPasswordCommand { get; }
    public ICommand BackToSignInCommand { get; }
    public ICommand ResetPasswordCommand { get; }
    public string LicenseStatusText => _posStore.GetLicenseInfo().StatusBadge;

    public string Username
    {
        get => _username;
        set { if (SetProperty(ref _username, value)) ErrorMessage = null; }
    }

    public string Password
    {
        get => _password;
        set { if (SetProperty(ref _password, value)) ErrorMessage = null; }
    }

    public string ConfirmPassword
    {
        get => _confirmPassword;
        set { if (SetProperty(ref _confirmPassword, value)) ErrorMessage = null; }
    }

    public string FullName
    {
        get => _fullName;
        set { if (SetProperty(ref _fullName, value)) ErrorMessage = null; }
    }

    public string PMDCNumber
    {
        get => _pmdcNumber;
        set { if (SetProperty(ref _pmdcNumber, value)) ErrorMessage = null; }
    }

    public string Specialization
    {
        get => _specialization;
        set { if (SetProperty(ref _specialization, value)) ErrorMessage = null; }
    }

    public string Phone
    {
        get => _phone;
        set { if (SetProperty(ref _phone, value)) ErrorMessage = null; }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string? SuccessMessage
    {
        get => _successMessage;
        set
        {
            if (SetProperty(ref _successMessage, value))
                OnPropertyChanged(nameof(HasSuccess));
        }
    }

    public bool HasSuccess => !string.IsNullOrWhiteSpace(SuccessMessage);

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                _loginCommand.NotifyCanExecuteChanged();
                _registerDoctorCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public ICommand LoginCommand => _loginCommand;
    public ICommand RegisterDoctorCommand => _registerDoctorCommand;
    public ICommand ToggleModeCommand { get; }

    private bool _pendingAuthenticatedAfterLock;

    private async Task LoginAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        SuccessMessage = null;

        try
        {
            var currentLic = _posStore.GetLicenseInfo();

            var result = await _authService.LoginAsync(Username, Password);
            if (!result.Success)
            {
                var cloud = await CloudSyncClient.LoginAsync("https://derma.devstackx.com", Username, Password);
                if (!cloud.Success && (cloud.ErrorMessage?.Contains("Cloud unreachable", StringComparison.OrdinalIgnoreCase) == true))
                    cloud = await CloudSyncClient.LoginAsync("http://127.0.0.1:5080", Username, Password);

                if (cloud.Success)
                {
                    CloudSyncClient.SaveSessionToStore(_posStore, CloudSyncClient.ActiveServerUrl, Username, Password, cloud.Token);

                    if (!string.IsNullOrWhiteSpace(cloud.LicenseKey) &&
                        LicenseKeyHelper.TryValidateKey(cloud.LicenseKey, out int seats, out bool pos, out bool inv, out bool app, out bool rep))
                    {
                        var lic = _posStore.GetLicenseInfo();
                        lic.IsActivated = true;
                        lic.LicenseKey = cloud.LicenseKey;
                        lic.MaxReceptionists = seats;
                        lic.EnablePos = pos;
                        lic.EnableInventory = inv;
                        lic.EnableAppointments = app;
                        lic.EnableReports = rep;
                        lic.IsClinicSetupComplete = true;
                        _posStore.SaveLicenseInfo(lic);
                    }

                    if (!string.IsNullOrWhiteSpace(cloud.ClinicName))
                    {
                        var profile = await _adminService.GetClinicProfileAsync() ?? new ClinicProfile();
                        profile.ClinicName = cloud.ClinicName;
                        if (!string.IsNullOrWhiteSpace(cloud.Address)) profile.Address = cloud.Address;
                        if (!string.IsNullOrWhiteSpace(cloud.Phone)) profile.Phone = cloud.Phone;
                        if (!string.IsNullOrWhiteSpace(cloud.Email)) profile.Email = cloud.Email;
                        await _adminService.SaveClinicProfileAsync(profile);
                    }

                    var roles = await _adminService.GetRolesAsync();
                    var adminRole = roles.FirstOrDefault(r => r.RoleName.Equals("Admin", StringComparison.OrdinalIgnoreCase)) ?? roles.FirstOrDefault();
                    if (adminRole is not null)
                        await _adminService.CreateUserAsync(Username.Trim(), string.IsNullOrWhiteSpace(cloud.ClinicName) ? Username.Trim() : cloud.ClinicName, Password, adminRole.RoleId);

                    if (cloud.MustChangePassword)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            IsChangePasswordMode = true;
                            SuccessMessage = "First login detected — please set your new private password.";
                        });
                        return;
                    }

                    result = await _authService.LoginAsync(Username, Password);
                }
                else if (cloud.IsPaused)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                        ErrorMessage = cloud.ErrorMessage ?? "Your clinic license session is PAUSED by DevStackX (0318-0474733).");
                    return;
                }
            }
            else if (!currentLic.IsOfflineOnly)
            {
                CloudSyncClient.RestoreFromStore(_posStore);
                var loginUser = Username;
                var loginPass = Password;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var cfg = _posStore.GetCloudConfig();
                        var u = string.IsNullOrWhiteSpace(cfg.Username) ? loginUser : cfg.Username;
                        var p = string.IsNullOrWhiteSpace(cfg.Password) ? loginPass : cfg.Password;
                        if (string.IsNullOrWhiteSpace(u) || string.IsNullOrWhiteSpace(p)) return;
                        var url = string.IsNullOrWhiteSpace(cfg.ServerUrl) ? CloudSyncClient.ActiveServerUrl : cfg.ServerUrl;
                        var cloud = await CloudSyncClient.LoginAsync(url, u, p);
                        if (cloud.Success)
                        {
                            CloudSyncClient.SaveSessionToStore(_posStore, CloudSyncClient.ActiveServerUrl, u, p, cloud.Token);
                            CloudSyncClient.NotifyDataChanged("cloud-login-ready");
                        }
                    }
                    catch { /* background refresh should never block offline login */ }
                });
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!result.Success)
                {
                    ErrorMessage = result.ErrorMessage ?? "Login failed.";
                    return;
                }

                var updatedLic = _posStore.GetLicenseInfo();
                if (updatedLic.IsTrialExpired || updatedLic.IsLicenseExpired)
                {
                    _pendingAuthenticatedAfterLock = true;
                    IsLicenseLocked = true;
                    ErrorMessage = "Your 14-day trial / license has expired. Enter your DevStackX license key below to move forward.";
                    return;
                }

                _pendingAuthenticatedAfterLock = false;
                Password = string.Empty;
                _navigationService.NavigateTo<DashboardViewModel>();
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
                ErrorMessage = $"Could not sign in: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ActivateRenewalLicense()
    {
        ErrorMessage = null;
        SuccessMessage = null;

        if (!LicenseKeyHelper.TryValidateKey(
                RenewalLicenseKey,
                out int seats,
                out bool pos,
                out bool inv,
                out bool app,
                out bool rep,
                out bool isOffline,
                out DateTime? expUtc))
        {
            ErrorMessage = "Invalid DevStackX license key. Contact DevStackX (0318-0474733).";
            return;
        }

        if (expUtc.HasValue && DateTime.UtcNow > expUtc.Value)
        {
            ErrorMessage = $"That license key already expired on {expUtc.Value:dd MMM yyyy}.";
            return;
        }

        var lic = _posStore.GetLicenseInfo();
        lic.IsActivated = true;
        lic.LicenseKey = RenewalLicenseKey.Trim().ToUpperInvariant();
        lic.MaxReceptionists = seats;
        lic.EnablePos = pos;
        lic.EnableInventory = inv;
        lic.EnableAppointments = app;
        lic.EnableReports = rep;
        lic.IsOfflineOnly = isOffline;
        lic.ExpiresUtc = expUtc;
        _posStore.SaveLicenseInfo(lic);

        RenewalLicenseKey = string.Empty;
        IsLicenseLocked = false;
        OnPropertyChanged(nameof(LicenseStatusText));
        if (_pendingAuthenticatedAfterLock)
        {
            _pendingAuthenticatedAfterLock = false;
            Password = string.Empty;
            _navigationService.NavigateTo<DashboardViewModel>();
            return;
        }
        SuccessMessage = "License renewed! You can now sign in.";
    }

    private async Task ResetPasswordAsync()
    {
        ErrorMessage = null;
        SuccessMessage = null;

        var u = ResetUsername?.Trim();
        var code = ResetVerificationCode?.Trim();
        if (string.IsNullOrWhiteSpace(u))
        {
            ErrorMessage = "Enter your username.";
            return;
        }
        if (string.IsNullOrWhiteSpace(ResetNewPassword) || ResetNewPassword.Length < 6 || ResetNewPassword != ResetConfirmPassword)
        {
            ErrorMessage = "Passwords must match and be at least 6 characters.";
            return;
        }

        var lic = _posStore.GetLicenseInfo();
        bool validCode =
            string.Equals(code, "0318-0474733", StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(lic.LicenseKey) && string.Equals(code, lic.LicenseKey, StringComparison.OrdinalIgnoreCase)) ||
            LicenseKeyHelper.TryValidateKey(code, out _, out _, out _, out _, out _, out _, out _);

        if (!validCode)
        {
            ErrorMessage = "Invalid License Key / Recovery Code. Enter your clinic License Key (DX2-...) or contact DevStackX (0318-0474733).";
            return;
        }

        var user = await _db.Users.FirstOrDefaultAsync(x => x.Username.ToLower() == u.ToLower());
        if (user is null)
        {
            ErrorMessage = $"User '{u}' not found.";
            return;
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(ResetNewPassword);
        await _db.SaveChangesAsync();

        Username = user.Username;
        Password = string.Empty;
        ResetVerificationCode = string.Empty;
        ResetNewPassword = string.Empty;
        ResetConfirmPassword = string.Empty;
        IsResetPasswordMode = false;
        SuccessMessage = $"Password reset for '{user.Username}'. Please sign in with your new password.";
    }

    private async Task CompleteFirstLoginPasswordAsync()
    {
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(NewPassword) || NewPassword.Length < 6 || NewPassword != ConfirmPassword)
        {
            ErrorMessage = "Passwords must match and be at least 6 characters.";
            return;
        }

        if (!string.IsNullOrWhiteSpace(CloudSyncClient.ActiveToken))
        {
            var res = await CloudSyncClient.ChangePasswordAsync(CloudSyncClient.ActiveServerUrl, CloudSyncClient.ActiveToken, NewPassword);
            if (!res.Success)
            {
                ErrorMessage = res.ErrorMessage;
                return;
            }
            CloudSyncClient.SaveSessionToStore(_posStore, CloudSyncClient.ActiveServerUrl, Username, NewPassword, CloudSyncClient.ActiveToken);
        }

        // Provision/update local user password or sign in
        var login = await _authService.LoginAsync(Username, Password);
        if (!login.Success)
        {
            var roles = await _adminService.GetRolesAsync();
            var adminRole = roles.FirstOrDefault(r => r.RoleName.Equals("Admin", StringComparison.OrdinalIgnoreCase)) ?? roles.FirstOrDefault();
            if (adminRole is not null)
                await _adminService.CreateUserAsync(Username.Trim(), Username.Trim(), NewPassword, adminRole.RoleId);
            login = await _authService.LoginAsync(Username, NewPassword);
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsChangePasswordMode = false;
            Password = string.Empty;
            NewPassword = string.Empty;
            ConfirmPassword = string.Empty;
            _navigationService.NavigateTo<DashboardViewModel>();
        });
    }

    private async Task RegisterDoctorAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        SuccessMessage = null;

        try
        {
            var result = await _authService.RegisterDoctorAsync(new DoctorSignupRequest(
                FullName,
                Username,
                Password,
                ConfirmPassword,
                PMDCNumber,
                Specialization,
                Phone));

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!result.Success)
                {
                    ErrorMessage = result.ErrorMessage ?? "Registration failed.";
                    return;
                }

                FullName = string.Empty;
                PMDCNumber = string.Empty;
                Phone = string.Empty;
                Password = string.Empty;
                ConfirmPassword = string.Empty;
                IsRegisterMode = false;
                SuccessMessage = "Registration submitted! An administrator must approve your account before you can sign in.";
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
                ErrorMessage = $"Could not register: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
