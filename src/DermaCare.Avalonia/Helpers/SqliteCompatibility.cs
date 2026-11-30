using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;
using DermaCare.Data;
using DermaCare.Data.Repositories;
using Microsoft.EntityFrameworkCore;

namespace DermaCare.Avalonia.Helpers;

public class SqliteAppointmentRepository : IAppointmentRepository
{
    private readonly DermaDbContext _context;
    private readonly AppointmentRepository _inner;

    public SqliteAppointmentRepository(DermaDbContext context)
    {
        _context = context;
        _inner = new AppointmentRepository(context);
    }

    public Task<Appointment?> GetByIdAsync(int appointmentId, CancellationToken ct = default) =>
        _inner.GetByIdAsync(appointmentId, ct);

    public async Task<IReadOnlyList<Appointment>> GetByDateAsync(DateTime date, int? doctorId = null, CancellationToken ct = default)
    {
        var day = date.Date;
        var q = _context.Appointments
            .Include(a => a.Patient)
            .Include(a => a.Doctor).ThenInclude(d => d!.User)
            .Where(a => a.AppointmentDate.Date == day);

        if (doctorId.HasValue)
            q = q.Where(a => a.DoctorId == doctorId.Value);

        var list = await q.ToListAsync(ct);
        return list
            .OrderBy(a => a.TokenSequence)
            .ThenBy(a => a.AppointmentTime)
            .ToList();
    }

    public Task<IReadOnlyList<Appointment>> GetTokenHistoryAsync(DateTime? from = null, DateTime? to = null, CancellationToken ct = default) =>
        _inner.GetTokenHistoryAsync(from, to, ct);

    public Task<int> GetNextTokenSequenceAsync(DateTime date, bool isWalkIn, CancellationToken ct = default) =>
        _inner.GetNextTokenSequenceAsync(date, isWalkIn, ct);

    public Task<bool> HasConflictAsync(int doctorId, DateTime date, TimeSpan time, int? excludeAppointmentId = null, CancellationToken ct = default) =>
        _inner.HasConflictAsync(doctorId, date, time, excludeAppointmentId, ct);

    public Task AddAsync(Appointment appointment, CancellationToken ct = default) =>
        _inner.AddAsync(appointment, ct);

    public Task UpdateAsync(Appointment appointment, CancellationToken ct = default) =>
        _inner.UpdateAsync(appointment, ct);
}

public class SqliteReportService : IReportService
{
    private readonly DermaDbContext _context;
    private readonly ReportService _inner;

    public SqliteReportService(DermaDbContext context)
    {
        _context = context;
        _inner = new ReportService(context);
    }

    public async Task<ClinicReportSummary> GenerateSummaryAsync(
        DateTime from,
        DateTime to,
        int? doctorId = null,
        CancellationToken ct = default)
    {
        var start = from.Date;
        var end = to.Date.AddDays(1);
        var utcStart = start.ToUniversalTime();
        var utcEnd = end.ToUniversalTime();

        var apptQuery = _context.Appointments
            .Include(a => a.Patient)
            .Include(a => a.Doctor).ThenInclude(d => d!.User)
            .Where(a => a.AppointmentDate >= start && a.AppointmentDate < end);

        if (doctorId.HasValue)
            apptQuery = apptQuery.Where(a => a.DoctorId == doctorId.Value);

        var appointments = (await apptQuery.ToListAsync(ct))
            .OrderBy(a => a.AppointmentDate)
            .ThenBy(a => a.AppointmentTime)
            .ToList();

        var invoices = await _context.Invoices
            .Include(i => i.Patient)
            .Where(i => i.IssuedAt >= utcStart && i.IssuedAt < utcEnd && i.Status != InvoiceStatus.Void)
            .OrderByDescending(i => i.IssuedAt)
            .ToListAsync(ct);

        var payments = await _context.Payments
            .Where(p => p.PaidAt >= utcStart && p.PaidAt < utcEnd)
            .ToListAsync(ct);

        var revenueByMethod = payments
            .GroupBy(p => p.Method)
            .Select(g => new PaymentMethodSummary(g.Key, g.Sum(p => p.Amount), g.Count()))
            .OrderByDescending(x => x.Amount)
            .ToList();

        var newPatients = await _context.Patients
            .CountAsync(p => p.CreatedAt >= utcStart && p.CreatedAt < utcEnd, ct);

        var users = await _context.Users
            .ToDictionaryAsync(u => u.UserId, u => u.FullName, ct);

        var discountsByUser = invoices
            .GroupBy(i => i.CollectedByUserId)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.DiscountAmount));

        var billCountsByUser = invoices
            .GroupBy(i => i.CollectedByUserId)
            .ToDictionary(g => g.Key, g => g.Count());

        var revenueByReceptionist = payments
            .GroupBy(p => p.ReceivedBy)
            .Select(g => new ReceptionistRevenueSummary(
                UserId: g.Key,
                ReceptionistName: g.Key > 0 && users.TryGetValue(g.Key, out var name) ? name : "System / Walk-in",
                TotalCollected: g.Sum(p => p.Amount),
                BillCount: billCountsByUser.TryGetValue(g.Key, out var cnt) ? cnt : g.Select(p => p.InvoiceId).Distinct().Count(),
                TotalDiscount: discountsByUser.TryGetValue(g.Key, out var disc) ? disc : 0m))
            .OrderByDescending(r => r.TotalCollected)
            .ToList();

        return new ClinicReportSummary(
            TotalAppointments: appointments.Count,
            CompletedAppointments: appointments.Count(a => a.Status == AppointmentStatus.Completed),
            NewPatients: newPatients,
            TotalBilled: invoices.Sum(i => i.TotalAmount),
            TotalCollected: payments.Sum(p => p.Amount),
            Appointments: appointments,
            Invoices: invoices,
            RevenueByMethod: revenueByMethod,
            TotalDiscount: invoices.Sum(i => i.DiscountAmount),
            RevenueByReceptionist: revenueByReceptionist);
    }

    public Task<IReadOnlyList<SupplierReportSummary>> GetSupplierReportAsync(
        DateTime from,
        DateTime to,
        string? supplierFilter = null,
        CancellationToken ct = default) =>
        _inner.GetSupplierReportAsync(from, to, supplierFilter, ct);

    public Task<IReadOnlyList<SupplierBatchDetail>> GetSupplierBatchDetailsAsync(
        DateTime from,
        DateTime to,
        string? supplierFilter = null,
        CancellationToken ct = default) =>
        _inner.GetSupplierBatchDetailsAsync(from, to, supplierFilter, ct);
}

public class SqliteBillingRepository : IBillingRepository
{
    private readonly DermaDbContext _context;
    private readonly BillingRepository _inner;

    public SqliteBillingRepository(DermaDbContext context)
    {
        _context = context;
        _inner = new BillingRepository(context);
    }

    public Task<Invoice?> GetInvoiceByIdAsync(int invoiceId, CancellationToken ct = default) =>
        _inner.GetInvoiceByIdAsync(invoiceId, ct);

    public Task<IReadOnlyList<Invoice>> GetInvoicesByPatientAsync(int patientId, CancellationToken ct = default) =>
        _inner.GetInvoicesByPatientAsync(patientId, ct);

    public Task<IReadOnlyList<Invoice>> GetRecentInvoicesAsync(int take = 50, CancellationToken ct = default) =>
        _inner.GetRecentInvoicesAsync(take, ct);

    public Task<IReadOnlyList<ServiceItem>> GetActiveServicesAsync(CancellationToken ct = default) =>
        _inner.GetActiveServicesAsync(ct);

    public Task<string> GenerateNextBillNumberAsync(CancellationToken ct = default) =>
        _inner.GenerateNextBillNumberAsync(ct);

    public async Task<decimal> GetTodaysRevenueAsync(CancellationToken ct = default)
    {
        var todayUtcStart = DateTime.Today.ToUniversalTime();
        var todayUtcEnd = DateTime.Today.AddDays(1).ToUniversalTime();
        var amounts = await _context.Payments
            .Where(p => p.PaidAt >= todayUtcStart && p.PaidAt < todayUtcEnd)
            .Select(p => p.Amount)
            .ToListAsync(ct);
        return amounts.Sum();
    }

    public async Task<decimal> GetTodaysRevenueByUserAsync(int userId, CancellationToken ct = default)
    {
        var todayUtcStart = DateTime.Today.ToUniversalTime();
        var todayUtcEnd = DateTime.Today.AddDays(1).ToUniversalTime();
        var amounts = await _context.Payments
            .Where(p => p.PaidAt >= todayUtcStart && p.PaidAt < todayUtcEnd && p.ReceivedBy == userId)
            .Select(p => p.Amount)
            .ToListAsync(ct);
        return amounts.Sum();
    }

    public Task<int> GetTodaysBillCountAsync(int? userId = null, CancellationToken ct = default) =>
        _inner.GetTodaysBillCountAsync(userId, ct);

    public async Task<decimal> GetTodaysDiscountsAsync(CancellationToken ct = default)
    {
        var todayUtcStart = DateTime.Today.ToUniversalTime();
        var todayUtcEnd = DateTime.Today.AddDays(1).ToUniversalTime();
        var discounts = await _context.Invoices
            .Where(i => i.IssuedAt >= todayUtcStart && i.IssuedAt < todayUtcEnd && i.Status != InvoiceStatus.Void)
            .Select(i => i.DiscountAmount)
            .ToListAsync(ct);
        return discounts.Sum();
    }

    public Task<ClinicProfile> GetClinicProfileAsync(CancellationToken ct = default) =>
        _inner.GetClinicProfileAsync(ct);

    public Task AddInvoiceAsync(Invoice invoice, CancellationToken ct = default) =>
        _inner.AddInvoiceAsync(invoice, ct);

    public Task UpdateInvoiceAsync(Invoice invoice, CancellationToken ct = default) =>
        _inner.UpdateInvoiceAsync(invoice, ct);

    public Task AddPaymentAsync(Payment payment, CancellationToken ct = default) =>
        _inner.AddPaymentAsync(payment, ct);
}
