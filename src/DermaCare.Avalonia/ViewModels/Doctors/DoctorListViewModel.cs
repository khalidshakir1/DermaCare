using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.Helpers;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.ViewModels.Doctors;

public class DoctorListViewModel : ViewModelBase
{
    private readonly IDoctorService _doctorService;
    private readonly INavigationService _navigationService;
    private Doctor? _selectedDoctor;
    private readonly RelayCommand _editDoctorCommand;

    public DoctorListViewModel(IDoctorService doctorService, INavigationService navigationService)
    {
        _doctorService = doctorService;
        _navigationService = navigationService;

        Doctors = new ObservableCollection<Doctor>();
        NewDoctorCommand = new RelayCommand(() =>
            _navigationService.NavigateTo<DoctorFormViewModel>(vm => _ = vm.InitializeAsync(null)));
        _editDoctorCommand = new RelayCommand(
            () => _navigationService.NavigateTo<DoctorFormViewModel>(vm => _ = vm.InitializeAsync(SelectedDoctor)),
            () => SelectedDoctor is not null);
        RefreshCommand = new AsyncRelayCommand(LoadAsync);

        _ = LoadAsync();
    }

    public ObservableCollection<Doctor> Doctors { get; }

    public Doctor? SelectedDoctor
    {
        get => _selectedDoctor;
        set
        {
            if (SetProperty(ref _selectedDoctor, value))
                _editDoctorCommand.NotifyCanExecuteChanged();
        }
    }

    public ICommand NewDoctorCommand { get; }
    public ICommand EditDoctorCommand => _editDoctorCommand;
    public ICommand RefreshCommand { get; }

    public async Task LoadAsync()
    {
        var items = await _doctorService.GetAllActiveAsync();
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Doctors.Clear();
            foreach (var d in items)
                Doctors.Add(d);
        });
    }
}
