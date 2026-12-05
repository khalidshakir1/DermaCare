using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.Helpers;
using DermaCare.Avalonia.ViewModels.Appointments;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;
using DermaCare.Reports;

namespace DermaCare.Avalonia.ViewModels.MedicalRecords;

public class ConsultationViewModel : ViewModelBase
{
    private readonly IMedicalRecordService _recordService;
    private readonly IBillingService _billingService;
    private readonly IInventoryService _inventoryService;
    private readonly INavigationService _navigationService;
    private readonly IFileDialogService _fileDialogService;
    private readonly PdfReportExporter _pdfExporter;
    private List<Medicine> _allMedicines = new();

    private Appointment? _appointment;
    private string _chiefComplaint = string.Empty;
    private string _diagnosis = string.Empty;
    private string? _icd10Code;
    private string _treatmentPlan = string.Empty;
    private string? _procedureNotes;

    private string _drugName = string.Empty;
    private string _dose = string.Empty;
    private string _frequency = "Twice daily";
    private string _duration = "7 days";
    private string? _instructions;
    private string? _statusMessage;

    private readonly AsyncRelayCommand _printPrescriptionCommand;
    private readonly AsyncRelayCommand _exportPdfCommand;

    public ConsultationViewModel(
        IMedicalRecordService recordService,
        IBillingService billingService,
        IInventoryService inventoryService,
        INavigationService navigationService,
        IFileDialogService fileDialogService,
        PdfReportExporter pdfExporter)
    {
        _recordService = recordService;
        _billingService = billingService;
        _inventoryService = inventoryService;
        _navigationService = navigationService;
        _fileDialogService = fileDialogService;
        _pdfExporter = pdfExporter;
        _ = LoadMedicinesCacheAsync();

        Prescriptions = new ObservableCollection<Prescription>();
        Photos = new ObservableCollection<PatientPhoto>();
        CommonIcd10Codes = new[]
        {
            "L70.0 - Acne vulgaris",
            "L20.9 - Atopic dermatitis",
            "L40.0 - Psoriasis vulgaris",
            "L30.9 - Dermatitis, unspecified",
            "B35.4 - Tinea corporis",
            "C44.9 - Skin neoplasm"
        };

        AddPrescriptionCommand = new RelayCommand(AddPrescription);
        RemovePrescriptionCommand = new RelayCommand<Prescription?>(rx =>
        {
            if (rx is not null) Prescriptions.Remove(rx);
        });
        AttachPhotoCommand = new AsyncRelayCommand(AttachPhotoAsync);
        SaveCommand = new AsyncRelayCommand(SaveAsync);
        _printPrescriptionCommand = new AsyncRelayCommand(PrintPrescriptionAsync, () => _appointment?.Patient is not null);
        _exportPdfCommand = new AsyncRelayCommand(ExportPrescriptionPdfAsync, () => _appointment?.Patient is not null);
        BackCommand = new RelayCommand(() => _navigationService.NavigateTo<AppointmentCalendarViewModel>());
    }

    public ObservableCollection<Prescription> Prescriptions { get; }
    public ObservableCollection<PatientPhoto> Photos { get; }
    public IReadOnlyList<string> CommonIcd10Codes { get; }

    public string HeaderTitle => _appointment is null
        ? "Consultation"
        : $"Consultation — {_appointment.DisplayPatientName} ({_appointment.AppointmentDate:d})";

    public string ChiefComplaint { get => _chiefComplaint; set => SetProperty(ref _chiefComplaint, value); }
    public string Diagnosis { get => _diagnosis; set => SetProperty(ref _diagnosis, value); }
    public string? Icd10Code { get => _icd10Code; set => SetProperty(ref _icd10Code, value); }
    public string TreatmentPlan { get => _treatmentPlan; set => SetProperty(ref _treatmentPlan, value); }
    public string? ProcedureNotes { get => _procedureNotes; set => SetProperty(ref _procedureNotes, value); }

    public string DrugName
    {
        get => _drugName;
        set
        {
            if (SetProperty(ref _drugName, value))
            {
                OnPropertyChanged(nameof(DrugStockIndicator));
                OnPropertyChanged(nameof(DrugStockForeground));
            }
        }
    }

    public string DrugStockIndicator
    {
        get
        {
            var term = DrugName?.Trim();
            if (string.IsNullOrWhiteSpace(term) || _allMedicines.Count == 0) return string.Empty;
            var match = _allMedicines.FirstOrDefault(m => m.Name.Equals(term, StringComparison.OrdinalIgnoreCase))
                        ?? _allMedicines.FirstOrDefault(m => m.Name.Contains(term, StringComparison.OrdinalIgnoreCase));
            if (match is null) return "Not in pharmacy catalog";
            if (match.CurrentStock <= 0) return $"{match.Name}: OUT OF STOCK (0)";
            if (match.CurrentStock <= match.MinStockLevel) return $"{match.Name}: Low Stock ({match.CurrentStock} {match.Unit}s, Rs. {match.SellingPrice:N0})";
            return $"{match.Name}: In Stock ({match.CurrentStock} {match.Unit}s, Rs. {match.SellingPrice:N0})";
        }
    }

    public string DrugStockForeground
    {
        get
        {
            var term = DrugName?.Trim();
            if (string.IsNullOrWhiteSpace(term)) return "#64748B";
            var match = _allMedicines.FirstOrDefault(m => m.Name.Equals(term, StringComparison.OrdinalIgnoreCase))
                        ?? _allMedicines.FirstOrDefault(m => m.Name.Contains(term, StringComparison.OrdinalIgnoreCase));
            if (match is null) return "#64748B";
            if (match.CurrentStock <= 0) return "#D32F2F";
            if (match.CurrentStock <= match.MinStockLevel) return "#EF6C00";
            return "#00796B";
        }
    }

    private async Task LoadMedicinesCacheAsync()
    {
        try
        {
            _allMedicines = (await _inventoryService.GetMedicinesAsync()).ToList();
            OnPropertyChanged(nameof(DrugStockIndicator));
            OnPropertyChanged(nameof(DrugStockForeground));
        }
        catch { }
    }
    public string Dose { get => _dose; set => SetProperty(ref _dose, value); }
    public string Frequency { get => _frequency; set => SetProperty(ref _frequency, value); }
    public string Duration { get => _duration; set => SetProperty(ref _duration, value); }
    public string? Instructions { get => _instructions; set => SetProperty(ref _instructions, value); }

    public string? StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public ICommand AddPrescriptionCommand { get; }
    public ICommand RemovePrescriptionCommand { get; }
    public ICommand AttachPhotoCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand PrintPrescriptionCommand => _printPrescriptionCommand;
    public ICommand ExportPdfCommand => _exportPdfCommand;
    public ICommand BackCommand { get; }

    public void Initialize(Appointment appointment)
    {
        _appointment = appointment;
        OnPropertyChanged(nameof(HeaderTitle));
        _printPrescriptionCommand.NotifyCanExecuteChanged();
        _exportPdfCommand.NotifyCanExecuteChanged();
    }

    private void AddPrescription()
    {
        if (string.IsNullOrWhiteSpace(DrugName) || string.IsNullOrWhiteSpace(Dose))
        {
            StatusMessage = "Drug name and dose are required.";
            return;
        }

        Prescriptions.Add(new Prescription
        {
            DrugName = DrugName.Trim(),
            Dose = Dose.Trim(),
            Frequency = Frequency.Trim(),
            Duration = Duration.Trim(),
            Instructions = Instructions?.Trim()
        });

        DrugName = string.Empty;
        Dose = string.Empty;
        Instructions = null;
        StatusMessage = null;
    }

    private async Task AttachPhotoAsync()
    {
        if (_appointment is null) return;
        var path = await _fileDialogService.OpenFileAsync(
            "Attach Clinical Photo",
            "Image Files",
            "jpg", "jpeg", "png", "bmp");

        if (!string.IsNullOrWhiteSpace(path))
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
                Photos.Add(new PatientPhoto
                {
                    PatientId = _appointment.PatientId ?? 0,
                    FilePath = path,
                    PhotoType = PhotoType.Before,
                    TakenAt = DateTime.UtcNow
                }));
        }
    }

    private async Task SaveAsync()
    {
        if (_appointment is null) return;

        var record = new MedicalRecord
        {
            AppointmentId = _appointment.AppointmentId,
            PatientId = _appointment.PatientId ?? 0,
            DoctorId = _appointment.DoctorId,
            ChiefComplaint = ChiefComplaint,
            Diagnosis = Diagnosis,
            ICD10Code = Icd10Code?.Split(' ')[0],
            TreatmentPlan = TreatmentPlan,
            ProcedureNotes = ProcedureNotes,
            Prescriptions = Prescriptions.ToList(),
            Photos = Photos.ToList()
        };

        var result = await _recordService.SaveConsultationAsync(record);
        if (result.Success)
            CloudSyncClient.NotifyDataChanged("consultation");
        await Dispatcher.UIThread.InvokeAsync(() =>
            StatusMessage = result.Success ? "Consultation saved successfully." : result.ErrorMessage);
    }

    private async Task ExportPrescriptionPdfAsync()
    {
        if (_appointment?.Patient is null) return;
        try
        {
            var path = await _fileDialogService.SaveFileAsync(
                "Save Prescription PDF",
                $"Prescription_{_appointment.Patient.PatientCode}_{DateTime.Today:yyyyMMdd}.pdf",
                "pdf",
                "PDF Files",
                "pdf");

            if (string.IsNullOrWhiteSpace(path)) return;

            var clinic = await _billingService.GetClinicProfileAsync();
            var record = new MedicalRecord
            {
                Diagnosis = Diagnosis,
                ICD10Code = Icd10Code?.Split(' ')[0],
                Doctor = _appointment.Doctor,
                Prescriptions = Prescriptions.ToList(),
                CreatedAt = DateTime.Now
            };

            _pdfExporter.ExportPrescription(record, _appointment.Patient, clinic ?? new ClinicProfile(), path);
            await Dispatcher.UIThread.InvokeAsync(() => StatusMessage = $"Prescription exported to {path}");
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() => StatusMessage = $"Could not export PDF: {ex.Message}");
        }
    }

    private async Task PrintPrescriptionAsync()
    {
        if (_appointment?.Patient is null) return;
        var clinic = await _billingService.GetClinicProfileAsync();
        var record = new MedicalRecord
        {
            Diagnosis = Diagnosis,
            ICD10Code = Icd10Code?.Split(' ')[0],
            Doctor = _appointment.Doctor,
            Prescriptions = Prescriptions.ToList(),
            CreatedAt = DateTime.Now
        };

        await ReceiptPrintHelper.ShowPrescriptionSlipAsync(record, _appointment.Patient, clinic);
        StatusMessage = "Prescription displayed.";
    }
}
