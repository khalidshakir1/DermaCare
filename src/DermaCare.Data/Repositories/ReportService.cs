using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace DermaCare.Data.Repositories;

public class ReportService : IReportService
{
    private readonly DermaDbContext _context;

    public ReportService(DermaDbContext context) => _context = context;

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

        var appointments = await apptQuery.OrderBy(a => a.AppointmentDate).ThenBy(a => a.AppointmentTime).ToListAsync(ct);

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

    public async Task<IReadOnlyList<SupplierReportSummary>> GetSupplierReportAsync(
        DateTime from,
        DateTime to,
        string? supplierFilter = null,
        CancellationToken ct = default)
    {
        var details = await GetSupplierBatchDetailsAsync(from, to, supplierFilter, ct);

        var utcStart = from.Date.ToUniversalTime();
        var utcEnd = to.Date.AddDays(1).ToUniversalTime();
        var returns = await _context.StockTransactions
            .Include(t => t.Medicine)
            .Where(t => t.TransactionType == StockTransactionType.Returned &&
                        t.Quantity < 0 &&
                        t.TransactionDate >= utcStart &&
                        t.TransactionDate < utcEnd)
            .ToListAsync(ct);

        var returnBatchIds = returns.Where(r => r.BatchId.HasValue).Select(r => r.BatchId!.Value).Distinct().ToList();
        var returnBatches = await _context.MedicineBatches
            .Where(b => returnBatchIds.Contains(b.BatchId))
            .ToDictionaryAsync(b => b.BatchId, ct);

        var returnsBySupplierMonth = returns
            .GroupBy(r =>
            {
                returnBatches.TryGetValue(r.BatchId ?? 0, out var b);
                var sup = !string.IsNullOrWhiteSpace(b?.Supplier)
                    ? b!.Supplier!.Trim()
                    : (!string.IsNullOrWhiteSpace(r.Medicine?.Company) ? r.Medicine!.Company!.Trim() : "Unspecified");
                var localDate = r.TransactionDate.ToLocalTime();
                return (Supplier: sup.ToUpperInvariant(), DisplaySupplier: sup, Year: localDate.Year, Month: localDate.Month);
            })
            .ToDictionary(
                g => (g.Key.Supplier, g.Key.Year, g.Key.Month),
                g => (
                    Display: g.Key.DisplaySupplier,
                    Units: g.Sum(x => Math.Abs(x.Quantity)),
                    Cost: g.Sum(x =>
                    {
                        returnBatches.TryGetValue(x.BatchId ?? 0, out var b);
                        var unitCost = b?.PurchasePrice > 0 ? b.PurchasePrice : (x.Medicine?.PurchasePrice ?? 0m);
                        return Math.Abs(x.Quantity) * unitCost;
                    })));

        var grouped = details
            .GroupBy(d => (Supplier: d.SupplierName.ToUpperInvariant(), d.PurchaseDate.Year, d.PurchaseDate.Month))
            .Select(g =>
            {
                var first = g.First();
                var key = (first.SupplierName.ToUpperInvariant(), first.PurchaseDate.Year, first.PurchaseDate.Month);
                var hasRet = returnsBySupplierMonth.TryGetValue(key, out var r);
                var retUnits = hasRet ? r.Units : g.Sum(x => x.UnitsReturned);
                var retCost = hasRet ? r.Cost : g.Sum(x => x.ReturnCost);
                var monthLabel = new DateTime(first.PurchaseDate.Year, first.PurchaseDate.Month, 1).ToString("MMM yyyy");
                return new SupplierReportSummary(
                    SupplierName: first.SupplierName,
                    MonthLabel: monthLabel,
                    BatchCount: g.Count(),
                    UnitsPurchased: g.Sum(x => x.UnitsPurchased),
                    PurchaseCost: g.Sum(x => x.TotalCost),
                    UnitsReturned: retUnits,
                    ReturnCost: retCost);
            })
            .ToList();

        foreach (var kvp in returnsBySupplierMonth)
        {
            if (!grouped.Any(g => g.SupplierName.Equals(kvp.Value.Display, StringComparison.OrdinalIgnoreCase) &&
                                  g.MonthLabel == new DateTime(kvp.Key.Year, kvp.Key.Month, 1).ToString("MMM yyyy")))
            {
                if (!string.IsNullOrWhiteSpace(supplierFilter) &&
                    !kvp.Value.Display.Contains(supplierFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                    continue;

                grouped.Add(new SupplierReportSummary(
                    SupplierName: kvp.Value.Display,
                    MonthLabel: new DateTime(kvp.Key.Year, kvp.Key.Month, 1).ToString("MMM yyyy"),
                    BatchCount: 0,
                    UnitsPurchased: 0,
                    PurchaseCost: 0m,
                    UnitsReturned: kvp.Value.Units,
                    ReturnCost: kvp.Value.Cost));
            }
        }

        return grouped.OrderByDescending(s => s.PurchaseCost).ThenByDescending(s => s.UnitsReturned).ToList();
    }

    public async Task<IReadOnlyList<SupplierBatchDetail>> GetSupplierBatchDetailsAsync(
        DateTime from,
        DateTime to,
        string? supplierFilter = null,
        CancellationToken ct = default)
    {
        var utcStart = from.Date.ToUniversalTime();
        var utcEnd = to.Date.AddDays(1).ToUniversalTime();

        var purchases = await _context.StockTransactions
            .Include(t => t.Medicine)
            .Where(t => t.TransactionType == StockTransactionType.Purchase &&
                        t.TransactionDate >= utcStart &&
                        t.TransactionDate < utcEnd)
            .OrderByDescending(t => t.TransactionDate)
            .ToListAsync(ct);

        var batchIds = purchases.Where(p => p.BatchId.HasValue).Select(p => p.BatchId!.Value).Distinct().ToList();
        var batches = await _context.MedicineBatches
            .Where(b => batchIds.Contains(b.BatchId))
            .ToDictionaryAsync(b => b.BatchId, ct);

        var returnsByBatch = await _context.StockTransactions
            .Where(t => t.TransactionType == StockTransactionType.Returned &&
                        t.Quantity < 0 &&
                        t.BatchId.HasValue &&
                        batchIds.Contains(t.BatchId.Value))
            .GroupBy(t => t.BatchId!.Value)
            .ToDictionaryAsync(g => g.Key, g => g.Sum(x => Math.Abs(x.Quantity)), ct);

        var list = purchases.Select(tx =>
        {
            batches.TryGetValue(tx.BatchId ?? 0, out var batch);
            var supplier = !string.IsNullOrWhiteSpace(batch?.Supplier)
                ? batch!.Supplier!.Trim()
                : (!string.IsNullOrWhiteSpace(tx.Medicine?.Company) ? tx.Medicine!.Company!.Trim() : "Unspecified");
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
        });

        if (!string.IsNullOrWhiteSpace(supplierFilter))
        {
            var term = supplierFilter.Trim();
            list = list.Where(x =>
                x.SupplierName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.MedicineName.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return list.ToList();
    }
}
