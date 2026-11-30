using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.Helpers;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.ViewModels.Patients;

public class PatientProfileViewModel : ViewModelBase
{
    private readonly IPatientService _patientService;
    private readonly INavigationService _navigationService;
    private Patient? _patient;
    private readonly RelayCommand _editCommand;

    public PatientProfileViewModel(IPatientService patientService, INavigationService navigationService)
    {
        _patientService = patientService;
        _navigationService = navigationService;

        Appointments = new ObservableCollection<Appointment>();
        MedicalRecords = new ObservableCollection<MedicalRecord>();
        Invoices = new ObservableCollection<Invoice>();

        BackCommand = new RelayCommand(() => _navigationService.NavigateTo<PatientListViewModel>());
        _editCommand = new RelayCommand(
            () => _navigationService.NavigateTo<PatientFormViewModel>(vm => vm.Initialize(Patient)),
            () => Patient is not null);
    }

    public Patient? Patient
    {
        get => _patient;
        private set
        {
            if (SetProperty(ref _patient, value))
                _editCommand.NotifyCanExecuteChanged();
        }
    }

    public ObservableCollection<Appointment> Appointments { get; }
    public ObservableCollection<MedicalRecord> MedicalRecords { get; }
    public ObservableCollection<Invoice> Invoices { get; }

    public ICommand BackCommand { get; }
    public ICommand EditCommand => _editCommand;

    public async Task LoadAsync(int patientId)
    {
        var patient = await _patientService.GetByIdAsync(patientId);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Patient = patient;
            Appointments.Clear();
            MedicalRecords.Clear();
            Invoices.Clear();

            if (patient is null) return;

            foreach (var a in patient.Appointments.OrderByDescending(x => x.AppointmentDate))
                Appointments.Add(a);
            foreach (var m in patient.MedicalRecords.OrderByDescending(x => x.CreatedAt))
                MedicalRecords.Add(m);
            foreach (var i in patient.Invoices.OrderByDescending(x => x.IssuedAt))
                Invoices.Add(i);
        });
    }
}
