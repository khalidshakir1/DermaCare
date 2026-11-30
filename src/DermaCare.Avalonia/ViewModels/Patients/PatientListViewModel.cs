using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.Helpers;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.ViewModels.Patients;

public class PatientListViewModel : ViewModelBase
{
    private readonly IPatientService _patientService;
    private readonly INavigationService _navigationService;

    private string _searchQuery = string.Empty;
    private bool _showInactive;
    private Patient? _selectedPatient;
    private bool _isBusy;

    private readonly RelayCommand _editPatientCommand;
    private readonly RelayCommand _viewProfileCommand;
    private readonly AsyncRelayCommand _deactivateCommand;

    public PatientListViewModel(IPatientService patientService, INavigationService navigationService)
    {
        _patientService = patientService;
        _navigationService = navigationService;

        Patients = new ObservableCollection<Patient>();
        SearchCommand = new AsyncRelayCommand(LoadPatientsAsync);
        NewPatientCommand = new RelayCommand(() =>
            _navigationService.NavigateTo<PatientFormViewModel>(vm => vm.Initialize(null)));
        _editPatientCommand = new RelayCommand(
            () => _navigationService.NavigateTo<PatientFormViewModel>(vm => vm.Initialize(SelectedPatient)),
            () => SelectedPatient is not null);
        _viewProfileCommand = new RelayCommand(
            () => _navigationService.NavigateTo<PatientProfileViewModel>(vm => _ = vm.LoadAsync(SelectedPatient!.PatientId)),
            () => SelectedPatient is not null);
        _deactivateCommand = new AsyncRelayCommand(
            DeactivateSelectedAsync,
            () => SelectedPatient is { IsActive: true });

        _ = LoadPatientsAsync();
    }

    public ObservableCollection<Patient> Patients { get; }

    public string SearchQuery
    {
        get => _searchQuery;
        set => SetProperty(ref _searchQuery, value);
    }

    public bool ShowInactive
    {
        get => _showInactive;
        set
        {
            if (SetProperty(ref _showInactive, value))
                _ = LoadPatientsAsync();
        }
    }

    public Patient? SelectedPatient
    {
        get => _selectedPatient;
        set
        {
            if (SetProperty(ref _selectedPatient, value))
            {
                _editPatientCommand.NotifyCanExecuteChanged();
                _viewProfileCommand.NotifyCanExecuteChanged();
                _deactivateCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    public ICommand SearchCommand { get; }
    public ICommand NewPatientCommand { get; }
    public ICommand EditPatientCommand => _editPatientCommand;
    public ICommand ViewProfileCommand => _viewProfileCommand;
    public ICommand DeactivateCommand => _deactivateCommand;

    public async Task LoadPatientsAsync()
    {
        IsBusy = true;
        try
        {
            var results = await _patientService.SearchAsync(SearchQuery, ShowInactive);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Patients.Clear();
                foreach (var p in results)
                    Patients.Add(p);
            });
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeactivateSelectedAsync()
    {
        if (SelectedPatient is null) return;
        await _patientService.DeactivateAsync(SelectedPatient.PatientId);
        await LoadPatientsAsync();
    }
}
