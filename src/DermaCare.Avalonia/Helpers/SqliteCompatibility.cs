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

    public async Task<IReadOnlyList<SupplierBatchDetail>> GetSupplierBatchDetailsAsync(
        DateTime from,
        DateTime to,
        string? supplierFilter = null,
        CancellationToken ct = default)
    {
        var utcStart = from.Date.ToUniversalTime();
        var utcEnd = to.Date.AddDays(1).ToUniversalTime();

        var txs = await _context.StockTransactions
            .Include(t => t.Medicine)
            .Where(t => t.TransactionDate >= utcStart && t.TransactionDate < utcEnd)
            .OrderByDescending(t => t.TransactionDate)
            .ToListAsync(ct);

        var batchIds = txs.Where(t => t.BatchId.HasValue).Select(t => t.BatchId!.Value).Distinct().ToList();
        var batches = await _context.MedicineBatches
            .Where(b => batchIds.Contains(b.BatchId))
            .ToDictionaryAsync(b => b.BatchId, ct);

        var purchases = txs.Where(t => t.TransactionType == StockTransactionType.Purchase).ToList();
        var returnsByBatch = txs
            .Where(t => t.TransactionType == StockTransactionType.Returned && t.Quantity < 0 && t.BatchId.HasValue)
            .GroupBy(t => t.BatchId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => Math.Abs(x.Quantity)));

        var list = purchases.Select(tx =>
        {
            batches.TryGetValue(tx.BatchId ?? 0, out var batch);
            var supplier = ResolveSupplier(batch, tx.Medicine);
            var unitCost = batch?.PurchasePrice > 0 ? batch.PurchasePrice : (tx.Medicine?.PurchasePrice ?? 0m);
            var returnedQty = batch is not null && returnsByBatch.TryGetValue(batch.BatchId, out var rq) ? rq : 0;

            return new SupplierBatchDetail(
                PurchaseDate: tx.TransactionDate.ToLocalTime(),
                SupplierName: supplier,
                MedicineName: tx.Medicine?.Name ?? "Unknown",
                BatchNumber: batch?.BatchNumber ?? "-",
                UnitsPurchased: tx.Quantity,
                UnitsReturned: returnedQty,
                TotalCost: tx.Quantity * unitCost,
                ReturnCost: returnedQty * unitCost);
        }).ToList();

        // Include standalone supplier returns (e.g. from earlier batches or seeded stock without a batch)
        var purchaseBatchSet = purchases.Where(p => p.BatchId.HasValue).Select(p => p.BatchId!.Value).ToHashSet();
        foreach (var ret in txs.Where(t => t.TransactionType == StockTransactionType.Returned && t.Quantity < 0 && (!t.BatchId.HasValue || !purchaseBatchSet.Contains(t.BatchId.Value))))
        {
            batches.TryGetValue(ret.BatchId ?? 0, out var batch);
            var unitCost = batch?.PurchasePrice > 0 ? batch.PurchasePrice : (ret.Medicine?.PurchasePrice ?? 0m);
            var retQty = Math.Abs(ret.Quantity);
            list.Add(new SupplierBatchDetail(
                PurchaseDate: ret.TransactionDate.ToLocalTime(),
                SupplierName: ResolveSupplier(batch, ret.Medicine),
                MedicineName: ret.Medicine?.Name ?? "Unknown",
                BatchNumber: batch?.BatchNumber ?? "-",
                UnitsPurchased: 0,
                UnitsReturned: retQty,
                TotalCost: 0m,
                ReturnCost: retQty * unitCost));
        }

        if (!string.IsNullOrWhiteSpace(supplierFilter))
        {
            var term = supplierFilter.Trim();
            list = list.Where(x =>
                x.SupplierName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.MedicineName.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return list;
    }

    public async Task<IReadOnlyList<SupplierMovementItem>> GetSupplierMovementsAsync(
        DateTime from,
        DateTime to,
        string? supplierFilter = null,
        CancellationToken ct = default)
    {
        var utcStart = from.Date.ToUniversalTime();
        var utcEnd = to.Date.AddDays(1).ToUniversalTime();

        var txs = await _context.StockTransactions
            .Include(t => t.Medicine)
            .Where(t => t.TransactionDate >= utcStart && t.TransactionDate < utcEnd)
            .OrderByDescending(t => t.TransactionDate)
            .ToListAsync(ct);

        var batchIds = txs.Where(t => t.BatchId.HasValue).Select(t => t.BatchId!.Value).Distinct().ToList();
        var batches = await _context.MedicineBatches
            .Where(b => batchIds.Contains(b.BatchId))
            .ToDictionaryAsync(b => b.BatchId, ct);

        var items = txs.Select(tx =>
        {
            batches.TryGetValue(tx.BatchId ?? 0, out var batch);
            var movementLabel = tx.TransactionType == StockTransactionType.Returned
                ? (tx.Quantity < 0 ? "Supplier Return" : "Patient Return")
                : tx.TransactionType.ToString();
            return new SupplierMovementItem(
                Date: tx.TransactionDate.ToLocalTime(),
                SupplierName: ResolveSupplier(batch, tx.Medicine),
                MedicineName: tx.Medicine?.Name ?? "Unknown",
                BatchNumber: batch?.BatchNumber ?? "-",
                MovementType: movementLabel,
                Quantity: Math.Abs(tx.Quantity),
                Notes: tx.Notes ?? string.Empty);
        });

        if (!string.IsNullOrWhiteSpace(supplierFilter))
        {
            var term = supplierFilter.Trim();
            items = items.Where(x =>
                x.SupplierName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.MedicineName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.MovementType.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return items.ToList();
    }

    private static string ResolveSupplier(MedicineBatch? batch, Medicine? medicine)
    {
        if (!string.IsNullOrWhiteSpace(batch?.Supplier))
            return batch!.Supplier!.Trim();
        if (!string.IsNullOrWhiteSpace(medicine?.Company))
            return medicine!.Company!.Trim();
        return "Unspecified";
    }
}

public record SupplierMovementItem(
    DateTime Date,
    string SupplierName,
    string MedicineName,
    string BatchNumber,
    string MovementType,
    int Quantity,
    string Notes);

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
