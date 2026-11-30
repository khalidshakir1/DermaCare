using System.Text;
using System.Threading.Tasks;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.Helpers;

public static class ReceiptPrintHelper
{
    public static Task ShowTokenSlipAsync(Appointment appointment, ClinicProfile? clinic)
    {
        var clinicName = clinic?.ClinicName ?? "DermaCare Clinic";
        var doctorName = appointment.Doctor?.User?.FullName ?? "Attending Doctor";
        var patientName = string.IsNullOrWhiteSpace(appointment.DisplayPatientName)
            ? "Walk-In Patient"
            : appointment.DisplayPatientName;

        var message =
            $"{clinicName}\n" +
            $"Token: {appointment.TokenNumber}\n" +
            $"Patient: {patientName}\n" +
            $"Doctor: {doctorName}\n" +
            $"Date: {appointment.AppointmentDate:dd MMM yyyy} {appointment.AppointmentTime:hh\\:mm}";

        return DialogHelper.ShowWarningAsync("Token Slip", message);
    }

    public static Task ShowBillSlipAsync(Invoice invoice, ClinicProfile? clinic)
    {
        var clinicName = clinic?.ClinicName ?? "DermaCare Clinic";
        var sb = new StringBuilder();
        sb.AppendLine(clinicName);
        sb.AppendLine($"Bill #: {invoice.BillNumber}");
        sb.AppendLine($"Customer: {invoice.DisplayCustomerName}");
        sb.AppendLine($"Date: {invoice.IssuedAt:dd MMM yyyy HH:mm}");
        sb.AppendLine($"Total: Rs. {invoice.TotalAmount:N2}");
        sb.AppendLine($"Paid: Rs. {invoice.PaidAmount:N2} | Balance: Rs. {invoice.BalanceDue:N2}");
        sb.AppendLine($"Status: {invoice.Status}");

        return DialogHelper.ShowWarningAsync("Bill Receipt", sb.ToString());
    }

    public static Task ShowPrescriptionSlipAsync(MedicalRecord record, Patient patient, ClinicProfile? clinic)
    {
        var clinicName = clinic?.ClinicName ?? "DermaCare Clinic";
        var sb = new StringBuilder();
        sb.AppendLine(clinicName);
        sb.AppendLine($"Patient: {patient.FullName} ({patient.PatientCode})");
        sb.AppendLine($"Diagnosis: {record.Diagnosis}");
        foreach (var rx in record.Prescriptions)
            sb.AppendLine($"• {rx.DrugName} {rx.Dose} — {rx.Frequency} ({rx.Duration})");

        return DialogHelper.ShowWarningAsync("Prescription", sb.ToString());
    }
}
