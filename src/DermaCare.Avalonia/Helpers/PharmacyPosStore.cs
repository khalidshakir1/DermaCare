using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;
using DermaCare.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DermaCare.Avalonia.Helpers;

public enum SearchMatchMode
{
    Contains,
    Prefix
}

public enum ReceiptTemplateKind
{
    Thermal80mm,
    A4,
    A5
}

public enum PurchaseOrderMode
{
    ReorderLevel,
    StockRange,
    Manual,
    SalesProjection
}

public class ItemMetadata
{
    public int MedicineId { get; set; }
    public int PackSize { get; set; } = 1;
    public int StripsPerBox { get; set; } = 1;
    public int UnitsPerStrip { get; set; } = 1;
    public string BaseUnit { get; set; } = "Unit";
    public string SubCategory { get; set; } = string.Empty;
    public string DefaultSupplier { get; set; } = string.Empty;
    public decimal TaxPercent { get; set; }
    public decimal WholesalePrice { get; set; }
    public decimal AverageCost { get; set; }
    public decimal MaxDiscountPercent { get; set; } = 100m;
    public int ReorderLevel { get; set; } = 20;
    public string RackLocation { get; set; } = string.Empty;
    public string TaxCode { get; set; } = string.Empty;
}

public record StockLedgerEntry(
    int LedgerId,
    int MedicineId,
    string MedicineName,
    int? BatchId,
    string BatchNumber,
    DateTime EntryDate,
    string RefNumber,
    string EntryType,
    int QtyIn,
    int QtyOut,
    int RunningBalance,
    decimal UnitCost,
    string Notes);

public record SupplierLedgerEntry(
    int SupplierLedgerId,
    string SupplierName,
    DateTime EntryDate,
    string RefNumber,
    string EntryType,
    decimal Debit,
    decimal Credit,
    decimal RunningBalance,
    string Notes);

public record SupplierPayableSummary(
    string SupplierName,
    decimal TotalPurchases,
    decimal TotalPaid,
    decimal TotalReturns,
    decimal RemainingPayable);

public record ProcedureRecipeItem(
    int RecipeId,
    int ServiceId,
    string ServiceName,
    int MedicineId,
    string MedicineName,
    int QuantityPerProcedure);

public record StockValuationRow(
    int MedicineId,
    string Name,
    string Category,
    string SubCategory,
    string PackDisplay,
    int CurrentStock,
    decimal CostPrice,
    decimal RetailPrice,
    decimal CostValue,
    decimal RetailValue,
    decimal PotentialProfit,
    bool IsLowStock,
    DateTime? NearestExpiry,
    string ExpiryBucket);

public record ProfitMarginRow(
    string Name,
    string Category,
    string ItemKind,
    int UnitsSold,
    decimal Revenue,
    decimal Cogs,
    decimal NetProfit,
    decimal MarginPercent);

public record StockMovementVelocityRow(
    int MedicineId,
    string Name,
    string Category,
    int CurrentStock,
    int UnitsSold,
    DateTime? LastMovementDate,
    string Status);

public class AppPosSettings
{
    public int ExpiryAlertDaysAhead { get; set; } = 15;
    public SearchMatchMode SearchMatchMode { get; set; } = SearchMatchMode.Contains;
    public bool ShowOnlyInStockInPos { get; set; }
    public bool AllowBelowCostSale { get; set; }
    public ReceiptTemplateKind ReceiptTemplate { get; set; } = ReceiptTemplateKind.Thermal80mm;
    public string ReceiptFooterText { get; set; } = "No return without receipt after 7 days.";
    public bool ShowPaymentBreakdownOnReceipt { get; set; } = true;
}

public class PurchaseLineDraft
{
    public int MedicineId { get; set; }
    public string MedicineName { get; set; } = string.Empty;
    public int PackSize { get; set; } = 1;
    public decimal Packs { get; set; } = 1m;
    public int BonusUnits { get; set; }
    public decimal TradePrice { get; set; }
    public decimal SalePrice { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal TaxPercent { get; set; }
    public string BatchNumber { get; set; } = string.Empty;
    public DateTime ExpiryDate { get; set; } = DateTime.Today.AddMonths(12);

    public int TotalLooseUnits => Math.Max(0, (int)Math.Round(Packs * Math.Max(1, PackSize)) + BonusUnits);
    public decimal LineNetAmount
    {
        get
        {
            var gross = Packs * TradePrice;
            var afterDisc = gross * (1m - Math.Clamp(DiscountPercent, 0m, 100m) / 100m);
            return afterDisc * (1m + Math.Max(0m, TaxPercent) / 100m);
        }
    }
}

public class PurchaseRecord
{
    public int PurchaseId { get; set; }
    public string GrnNumber { get; set; } = string.Empty;
    public string InvoiceNumber { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public string PurchaseType { get; set; } = "Cash";
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal FlatDiscount { get; set; }
    public string Remarks { get; set; } = string.Empty;
    public DateTime PurchaseDate { get; set; }
    public List<PurchaseLineDraft> Items { get; set; } = new();
}

public class PurchaseOrderItemRow
{
    public int MedicineId { get; set; }
    public string MedicineName { get; set; } = string.Empty;
    public string Supplier { get; set; } = string.Empty;
    public int CurrentStock { get; set; }
    public int ReorderLevel { get; set; }
    public int ProjectedSales { get; set; }
    public int SuggestedOrderQty { get; set; }
    public int OrderQty { get; set; }
    public decimal EstimatedUnitCost { get; set; }
    public decimal EstimatedTotal => OrderQty * EstimatedUnitCost;
    public string StatusLabel => SuggestedOrderQty > 0 ? "REORDER" : "SUFFICIENT";
}

public class SaleReturnLine
{
    public int MedicineId { get; set; }
    public string Description { get; set; } = string.Empty;
    public int SoldQuantity { get; set; }
    public int ReturnQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal RefundAmount => ReturnQuantity * UnitPrice;
}

public class SupplierInfo
{
    public int SupplierId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Company { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class LicenseInfo
{
    public bool IsActivated { get; set; }
    public string LicenseKey { get; set; } = string.Empty;
    public DateTime TrialStartUtc { get; set; } = DateTime.UtcNow;
    public int TrialDays { get; set; } = 14;
    public int MaxReceptionists { get; set; } = 3;
    public bool EnablePos { get; set; } = true;
    public bool EnableInventory { get; set; } = true;
    public bool EnableAppointments { get; set; } = true;
    public bool EnableReports { get; set; } = true;
    public bool IsClinicSetupComplete { get; set; }
    public bool IsOfflineOnly { get; set; }
    public DateTime? ExpiresUtc { get; set; }

    public int TrialDaysRemaining => Math.Max(0, TrialDays - (int)(DateTime.UtcNow - TrialStartUtc).TotalDays);
    public bool IsTrialExpired => !IsActivated && TrialDaysRemaining <= 0;
    public bool IsLicenseExpired => IsActivated && ExpiresUtc.HasValue && DateTime.UtcNow > ExpiresUtc.Value;
    public string StatusBadge
    {
        get
        {
            if (!IsActivated) return $"TRIAL ({TrialDaysRemaining}d left)";
            var mode = IsOfflineOnly ? "OFFLINE DESKTOP" : "ONLINE + MOBILE";
            var exp = ExpiresUtc.HasValue ? $"Exp: {ExpiresUtc.Value:dd MMM yyyy}" : "Lifetime";
            return IsLicenseExpired
                ? $"EXPIRED ({mode} • {exp})"
                : $"LICENSED {mode} ({MaxReceptionists} Rec • {exp})";
        }
    }
}

public class CloudSyncConfig
{
    public string ServerUrl { get; set; } = "https://derma.devstackx.com";
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string ActiveToken { get; set; } = string.Empty;
    public DateTime? LastSyncUtc { get; set; }
}

public class PharmacyPosStore
{
    private readonly string _connectionString;

    public PharmacyPosStore()
    {
        var dbPath = DatabaseInitializer.GetSqliteDatabasePath();
        _connectionString = $"Data Source={dbPath}";
        EnsureTables();
    }

    public PharmacyPosStore(string sqliteConnectionString)
    {
        _connectionString = sqliteConnectionString;
        EnsureTables();
    }

    private void EnsureTables()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS ItemExtensions (
                MedicineId INTEGER PRIMARY KEY,
                PackSize INTEGER NOT NULL DEFAULT 1,
                WholesalePrice REAL NOT NULL DEFAULT 0,
                AverageCost REAL NOT NULL DEFAULT 0,
                MaxDiscountPercent REAL NOT NULL DEFAULT 100,
                ReorderLevel INTEGER NOT NULL DEFAULT 20,
                RackLocation TEXT NOT NULL DEFAULT '',
                TaxCode TEXT NOT NULL DEFAULT ''
            );

            CREATE TABLE IF NOT EXISTS Purchases (
                PurchaseId INTEGER PRIMARY KEY AUTOINCREMENT,
                GrnNumber TEXT NOT NULL,
                InvoiceNumber TEXT NOT NULL,
                SupplierName TEXT NOT NULL,
                PurchaseType TEXT NOT NULL,
                TotalAmount REAL NOT NULL,
                PaidAmount REAL NOT NULL,
                FlatDiscount REAL NOT NULL DEFAULT 0,
                Remarks TEXT NOT NULL DEFAULT '',
                PurchaseDate TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS PurchaseItems (
                PurchaseItemId INTEGER PRIMARY KEY AUTOINCREMENT,
                PurchaseId INTEGER NOT NULL,
                MedicineId INTEGER NOT NULL,
                MedicineName TEXT NOT NULL,
                PackSize INTEGER NOT NULL,
                Packs REAL NOT NULL,
                BonusUnits INTEGER NOT NULL,
                TradePrice REAL NOT NULL,
                SalePrice REAL NOT NULL,
                DiscountPercent REAL NOT NULL,
                TaxPercent REAL NOT NULL,
                BatchNumber TEXT NOT NULL,
                ExpiryDate TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS PurchaseOrders (
                PurchaseOrderId INTEGER PRIMARY KEY AUTOINCREMENT,
                PoNumber TEXT NOT NULL,
                Mode TEXT NOT NULL,
                CreatedAt TEXT NOT NULL,
                TotalEstimatedCost REAL NOT NULL
            );

            CREATE TABLE IF NOT EXISTS PurchaseOrderItems (
                PurchaseOrderItemId INTEGER PRIMARY KEY AUTOINCREMENT,
                PurchaseOrderId INTEGER NOT NULL,
                MedicineId INTEGER NOT NULL,
                MedicineName TEXT NOT NULL,
                Supplier TEXT NOT NULL,
                OrderQty INTEGER NOT NULL,
                EstimatedUnitCost REAL NOT NULL
            );

            CREATE TABLE IF NOT EXISTS SaleReturns (
                SaleReturnId INTEGER PRIMARY KEY AUTOINCREMENT,
                ReturnNumber TEXT NOT NULL,
                OriginalInvoiceId INTEGER NULL,
                OriginalBillNumber TEXT NOT NULL DEFAULT '',
                IsReceiptless INTEGER NOT NULL DEFAULT 0,
                TotalRefund REAL NOT NULL,
                Reason TEXT NOT NULL DEFAULT '',
                ReturnedAt TEXT NOT NULL,
                UserId INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS SaleReturnItems (
                SaleReturnItemId INTEGER PRIMARY KEY AUTOINCREMENT,
                SaleReturnId INTEGER NOT NULL,
                MedicineId INTEGER NOT NULL,
                Description TEXT NOT NULL,
                Quantity INTEGER NOT NULL,
                UnitPrice REAL NOT NULL
            );

            CREATE TABLE IF NOT EXISTS AppPosSettings (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                ExpiryAlertDaysAhead INTEGER NOT NULL DEFAULT 15,
                SearchMatchMode INTEGER NOT NULL DEFAULT 0,
                ShowOnlyInStockInPos INTEGER NOT NULL DEFAULT 0,
                AllowBelowCostSale INTEGER NOT NULL DEFAULT 0,
                ReceiptTemplate INTEGER NOT NULL DEFAULT 0,
                ReceiptFooterText TEXT NOT NULL DEFAULT 'No return without receipt after 7 days.',
                ShowPaymentBreakdownOnReceipt INTEGER NOT NULL DEFAULT 1
            );

            INSERT OR IGNORE INTO AppPosSettings (Id) VALUES (1);

            CREATE TABLE IF NOT EXISTS Suppliers (
                SupplierId INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL UNIQUE,
                Phone TEXT NOT NULL DEFAULT '',
                Company TEXT NOT NULL DEFAULT '',
                Address TEXT NOT NULL DEFAULT '',
                Notes TEXT NOT NULL DEFAULT '',
                CreatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS LicenseConfig (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                IsActivated INTEGER NOT NULL DEFAULT 0,
                LicenseKey TEXT NOT NULL DEFAULT '',
                TrialStartUtc TEXT NOT NULL,
                TrialDays INTEGER NOT NULL DEFAULT 14,
                MaxReceptionists INTEGER NOT NULL DEFAULT 3,
                EnablePos INTEGER NOT NULL DEFAULT 1,
                EnableInventory INTEGER NOT NULL DEFAULT 1,
                EnableAppointments INTEGER NOT NULL DEFAULT 1,
                EnableReports INTEGER NOT NULL DEFAULT 1,
                IsClinicSetupComplete INTEGER NOT NULL DEFAULT 0
            );

            INSERT OR IGNORE INTO LicenseConfig (Id, TrialStartUtc) VALUES (1, datetime('now'));

            CREATE TABLE IF NOT EXISTS CloudConfig (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                ServerUrl TEXT NOT NULL DEFAULT 'https://derma.devstackx.com',
                Username TEXT NOT NULL DEFAULT '',
                Password TEXT NOT NULL DEFAULT '',
                ActiveToken TEXT NOT NULL DEFAULT '',
                LastSyncUtc TEXT NULL
            );

            INSERT OR IGNORE INTO CloudConfig (Id) VALUES (1);

            CREATE TABLE IF NOT EXISTS CatalogSeedState (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                SeededAtUtc TEXT NOT NULL,
                ImportedCount INTEGER NOT NULL DEFAULT 0,
                SeedSource TEXT NOT NULL DEFAULT ''
            );

            CREATE TABLE IF NOT EXISTS StockLedger (
                LedgerId INTEGER PRIMARY KEY AUTOINCREMENT,
                MedicineId INTEGER NOT NULL,
                MedicineName TEXT NOT NULL DEFAULT '',
                BatchId INTEGER NULL,
                BatchNumber TEXT NOT NULL DEFAULT '',
                EntryDateUtc TEXT NOT NULL,
                RefNumber TEXT NOT NULL DEFAULT '',
                EntryType TEXT NOT NULL,
                QtyIn INTEGER NOT NULL DEFAULT 0,
                QtyOut INTEGER NOT NULL DEFAULT 0,
                RunningBalance INTEGER NOT NULL DEFAULT 0,
                UnitCost REAL NOT NULL DEFAULT 0,
                Notes TEXT NOT NULL DEFAULT '',
                UserId INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS SupplierLedger (
                SupplierLedgerId INTEGER PRIMARY KEY AUTOINCREMENT,
                SupplierName TEXT NOT NULL,
                EntryDateUtc TEXT NOT NULL,
                RefNumber TEXT NOT NULL DEFAULT '',
                EntryType TEXT NOT NULL,
                Debit REAL NOT NULL DEFAULT 0,
                Credit REAL NOT NULL DEFAULT 0,
                RunningBalance REAL NOT NULL DEFAULT 0,
                Notes TEXT NOT NULL DEFAULT '',
                UserId INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS ProcedureRecipes (
                RecipeId INTEGER PRIMARY KEY AUTOINCREMENT,
                ServiceId INTEGER NOT NULL,
                ServiceName TEXT NOT NULL,
                MedicineId INTEGER NOT NULL,
                MedicineName TEXT NOT NULL,
                QuantityPerProcedure INTEGER NOT NULL DEFAULT 1
            );
            """;
        cmd.ExecuteNonQuery();

        foreach (var alterSql in new[]
        {
            "ALTER TABLE CatalogSeedState ADD COLUMN SeedSource TEXT NOT NULL DEFAULT ''",
            "ALTER TABLE ItemExtensions ADD COLUMN SubCategory TEXT NOT NULL DEFAULT ''",
            "ALTER TABLE ItemExtensions ADD COLUMN DefaultSupplier TEXT NOT NULL DEFAULT ''",
            "ALTER TABLE ItemExtensions ADD COLUMN StripsPerBox INTEGER NOT NULL DEFAULT 1",
            "ALTER TABLE ItemExtensions ADD COLUMN UnitsPerStrip INTEGER NOT NULL DEFAULT 1",
            "ALTER TABLE ItemExtensions ADD COLUMN BaseUnit TEXT NOT NULL DEFAULT 'Unit'",
            "ALTER TABLE ItemExtensions ADD COLUMN TaxPercent REAL NOT NULL DEFAULT 0"
        })
        {
            try
            {
                using var alterCmd = conn.CreateCommand();
                alterCmd.CommandText = alterSql;
                alterCmd.ExecuteNonQuery();
            }
            catch { /* Column already exists */ }
        }
    }

    public Dictionary<int, ItemMetadata> GetAllItemMetadata()
    {
        var map = new Dictionary<int, ItemMetadata>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT MedicineId, PackSize, WholesalePrice, AverageCost, MaxDiscountPercent, ReorderLevel, RackLocation, TaxCode,
                   SubCategory, DefaultSupplier, StripsPerBox, UnitsPerStrip, BaseUnit, TaxPercent
            FROM ItemExtensions
            """;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var meta = new ItemMetadata
            {
                MedicineId = r.GetInt32(0),
                PackSize = Math.Max(1, r.GetInt32(1)),
                WholesalePrice = Convert.ToDecimal(r.GetDouble(2)),
                AverageCost = Convert.ToDecimal(r.GetDouble(3)),
                MaxDiscountPercent = Convert.ToDecimal(r.GetDouble(4)),
                ReorderLevel = r.GetInt32(5),
                RackLocation = r.GetString(6),
                TaxCode = r.GetString(7),
                SubCategory = r.IsDBNull(8) ? string.Empty : r.GetString(8),
                DefaultSupplier = r.IsDBNull(9) ? string.Empty : r.GetString(9),
                StripsPerBox = r.IsDBNull(10) ? 1 : Math.Max(1, r.GetInt32(10)),
                UnitsPerStrip = r.IsDBNull(11) ? 1 : Math.Max(1, r.GetInt32(11)),
                BaseUnit = r.IsDBNull(12) ? "Unit" : r.GetString(12),
                TaxPercent = r.IsDBNull(13) ? 0m : Convert.ToDecimal(r.GetDouble(13))
            };
            map[meta.MedicineId] = meta;
        }
        return map;
    }

    public ItemMetadata GetItemMetadata(int medicineId, decimal fallbackCost = 0m)
    {
        var map = GetAllItemMetadata();
        if (map.TryGetValue(medicineId, out var meta))
            return meta;
        return new ItemMetadata { MedicineId = medicineId, AverageCost = fallbackCost };
    }

    public void SaveItemMetadata(ItemMetadata meta)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ItemExtensions (MedicineId, PackSize, WholesalePrice, AverageCost, MaxDiscountPercent, ReorderLevel, RackLocation, TaxCode,
                                        SubCategory, DefaultSupplier, StripsPerBox, UnitsPerStrip, BaseUnit, TaxPercent)
            VALUES ($id, $pack, $ws, $avg, $maxd, $reord, $rack, $tax, $sub, $sup, $spb, $ups, $bu, $txp)
            ON CONFLICT(MedicineId) DO UPDATE SET
                PackSize = excluded.PackSize,
                WholesalePrice = excluded.WholesalePrice,
                AverageCost = excluded.AverageCost,
                MaxDiscountPercent = excluded.MaxDiscountPercent,
                ReorderLevel = excluded.ReorderLevel,
                RackLocation = excluded.RackLocation,
                TaxCode = excluded.TaxCode,
                SubCategory = excluded.SubCategory,
                DefaultSupplier = excluded.DefaultSupplier,
                StripsPerBox = excluded.StripsPerBox,
                UnitsPerStrip = excluded.UnitsPerStrip,
                BaseUnit = excluded.BaseUnit,
                TaxPercent = excluded.TaxPercent;
            """;
        cmd.Parameters.AddWithValue("$id", meta.MedicineId);
        cmd.Parameters.AddWithValue("$pack", Math.Max(1, meta.PackSize));
        cmd.Parameters.AddWithValue("$ws", (double)meta.WholesalePrice);
        cmd.Parameters.AddWithValue("$avg", (double)meta.AverageCost);
        cmd.Parameters.AddWithValue("$maxd", (double)Math.Clamp(meta.MaxDiscountPercent, 0m, 100m));
        cmd.Parameters.AddWithValue("$reord", Math.Max(0, meta.ReorderLevel));
        cmd.Parameters.AddWithValue("$rack", meta.RackLocation ?? string.Empty);
        cmd.Parameters.AddWithValue("$tax", meta.TaxCode ?? string.Empty);
        cmd.Parameters.AddWithValue("$sub", meta.SubCategory ?? string.Empty);
        cmd.Parameters.AddWithValue("$sup", meta.DefaultSupplier ?? string.Empty);
        cmd.Parameters.AddWithValue("$spb", Math.Max(1, meta.StripsPerBox));
        cmd.Parameters.AddWithValue("$ups", Math.Max(1, meta.UnitsPerStrip));
        cmd.Parameters.AddWithValue("$bu", string.IsNullOrWhiteSpace(meta.BaseUnit) ? "Unit" : meta.BaseUnit.Trim());
        cmd.Parameters.AddWithValue("$txp", (double)Math.Max(0m, meta.TaxPercent));
        cmd.ExecuteNonQuery();
    }

    public static string FormatPackAndLoose(int totalLooseUnits, int packSize)
    {
        var ps = Math.Max(1, packSize);
        if (ps <= 1) return $"{totalLooseUnits} units";
        var packs = totalLooseUnits / ps;
        var loose = totalLooseUnits % ps;
        return $"{packs} pk ({ps}) + {loose} loose = {totalLooseUnits}";
    }

    public static decimal LooseToFractionalPacks(int looseUnits, int packSize)
    {
        var ps = Math.Max(1, packSize);
        if (ps <= 1) return looseUnits;
        var packs = looseUnits / ps;
        var rem = looseUnits % ps;
        var divisor = ps >= 100 ? 100m : 10m;
        return packs + (rem / divisor);
    }

    public AppPosSettings GetSettings()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT ExpiryAlertDaysAhead, SearchMatchMode, ShowOnlyInStockInPos, AllowBelowCostSale, ReceiptTemplate, ReceiptFooterText, ShowPaymentBreakdownOnReceipt FROM AppPosSettings WHERE Id = 1";
        using var r = cmd.ExecuteReader();
        if (r.Read())
        {
            return new AppPosSettings
            {
                ExpiryAlertDaysAhead = r.GetInt32(0),
                SearchMatchMode = (SearchMatchMode)r.GetInt32(1),
                ShowOnlyInStockInPos = r.GetInt32(2) != 0,
                AllowBelowCostSale = r.GetInt32(3) != 0,
                ReceiptTemplate = (ReceiptTemplateKind)r.GetInt32(4),
                ReceiptFooterText = r.GetString(5),
                ShowPaymentBreakdownOnReceipt = r.GetInt32(6) != 0
            };
        }
        return new AppPosSettings();
    }

    public void SaveSettings(AppPosSettings s)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE AppPosSettings SET
                ExpiryAlertDaysAhead = $exp,
                SearchMatchMode = $match,
                ShowOnlyInStockInPos = $instock,
                AllowBelowCostSale = $below,
                ReceiptTemplate = $tpl,
                ReceiptFooterText = $footer,
                ShowPaymentBreakdownOnReceipt = $pay
            WHERE Id = 1;
            """;
        cmd.Parameters.AddWithValue("$exp", Math.Clamp(s.ExpiryAlertDaysAhead, 1, 730));
        cmd.Parameters.AddWithValue("$match", (int)s.SearchMatchMode);
        cmd.Parameters.AddWithValue("$instock", s.ShowOnlyInStockInPos ? 1 : 0);
        cmd.Parameters.AddWithValue("$below", s.AllowBelowCostSale ? 1 : 0);
        cmd.Parameters.AddWithValue("$tpl", (int)s.ReceiptTemplate);
        cmd.Parameters.AddWithValue("$footer", s.ReceiptFooterText ?? string.Empty);
        cmd.Parameters.AddWithValue("$pay", s.ShowPaymentBreakdownOnReceipt ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public bool IsDuplicatePurchaseInvoice(string invoiceNumber, int? excludePurchaseId = null)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber)) return false;
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = excludePurchaseId.HasValue
            ? "SELECT COUNT(1) FROM Purchases WHERE LOWER(InvoiceNumber) = LOWER($inv) AND PurchaseId != $pid"
            : "SELECT COUNT(1) FROM Purchases WHERE LOWER(InvoiceNumber) = LOWER($inv)";
        cmd.Parameters.AddWithValue("$inv", invoiceNumber.Trim());
        if (excludePurchaseId.HasValue)
            cmd.Parameters.AddWithValue("$pid", excludePurchaseId.Value);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    public async Task<ServiceResult<PurchaseRecord>> SavePurchaseAsync(
        DermaDbContext db,
        IInventoryService inventoryService,
        PurchaseRecord record,
        int userId)
    {
        if (string.IsNullOrWhiteSpace(record.InvoiceNumber))
            return new ServiceResult<PurchaseRecord>(false, ErrorMessage: "Vendor Invoice Number is required.");
        if (string.IsNullOrWhiteSpace(record.SupplierName))
            return new ServiceResult<PurchaseRecord>(false, ErrorMessage: "Supplier / Vendor is required.");
        if (record.Items.Count == 0)
            return new ServiceResult<PurchaseRecord>(false, ErrorMessage: "Add at least one purchase item.");
        if (record.PaidAmount < 0)
            return new ServiceResult<PurchaseRecord>(false, ErrorMessage: "Paid amount cannot be negative.");
        if (IsDuplicatePurchaseInvoice(record.InvoiceNumber, record.PurchaseId > 0 ? record.PurchaseId : null))
            return new ServiceResult<PurchaseRecord>(false, ErrorMessage: $"Duplicate vendor invoice number '{record.InvoiceNumber}'. Use Modify in Purchase History to edit an existing invoice.");

        var gross = record.Items.Sum(i => i.LineNetAmount);
        record.TotalAmount = Math.Max(0m, gross - Math.Max(0m, record.FlatDiscount));

        if (record.PurchaseType == "Cash" && record.PaidAmount <= 0)
            record.PaidAmount = record.TotalAmount;

        // Apply stock batches & weighted average cost
        foreach (var line in record.Items)
        {
            var looseQty = line.TotalLooseUnits;
            if (looseQty <= 0) continue;

            var med = await db.Medicines.FindAsync(line.MedicineId);
            if (med is null) continue;

            var oldStock = Math.Max(0, med.CurrentStock);
            var meta = GetItemMetadata(med.MedicineId, med.PurchasePrice);
            var unitTradeCost = line.PackSize > 1 ? line.TradePrice / line.PackSize : line.TradePrice;
            var oldAvg = meta.AverageCost > 0 ? meta.AverageCost : med.PurchasePrice;
            var newAvg = (oldStock + looseQty) > 0
                ? ((oldStock * oldAvg) + (looseQty * unitTradeCost)) / (oldStock + looseQty)
                : unitTradeCost;

            meta.AverageCost = Math.Round(newAvg, 2);
            SaveItemMetadata(meta);

            var unitSale = line.PackSize > 1 ? line.SalePrice / line.PackSize : line.SalePrice;
            var batchNo = string.IsNullOrWhiteSpace(line.BatchNumber)
                ? $"B-{DateTime.Now:yyyyMMdd}-{line.MedicineId}"
                : line.BatchNumber.Trim();

            await inventoryService.AddStockPurchaseAsync(
                med.MedicineId,
                batchNo,
                line.ExpiryDate,
                looseQty,
                Math.Round(unitTradeCost, 2),
                Math.Round(unitSale > 0 ? unitSale : med.SellingPrice, 2),
                record.SupplierName.Trim(),
                $"GRN {record.InvoiceNumber}: {record.Remarks}".Trim(),
                userId);
        }

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();

        if (record.PurchaseId > 0)
        {
            using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "DELETE FROM PurchaseItems WHERE PurchaseId = $pid";
            del.Parameters.AddWithValue("$pid", record.PurchaseId);
            del.ExecuteNonQuery();

            using var upd = conn.CreateCommand();
            upd.Transaction = tx;
            upd.CommandText = """
                UPDATE Purchases SET
                    InvoiceNumber = $inv, SupplierName = $sup, PurchaseType = $type,
                    TotalAmount = $tot, PaidAmount = $paid, FlatDiscount = $disc, Remarks = $rem
                WHERE PurchaseId = $pid
                """;
            upd.Parameters.AddWithValue("$inv", record.InvoiceNumber.Trim());
            upd.Parameters.AddWithValue("$sup", record.SupplierName.Trim());
            upd.Parameters.AddWithValue("$type", record.PurchaseType);
            upd.Parameters.AddWithValue("$tot", (double)record.TotalAmount);
            upd.Parameters.AddWithValue("$paid", (double)record.PaidAmount);
            upd.Parameters.AddWithValue("$disc", (double)record.FlatDiscount);
            upd.Parameters.AddWithValue("$rem", record.Remarks ?? string.Empty);
            upd.Parameters.AddWithValue("$pid", record.PurchaseId);
            upd.ExecuteNonQuery();
        }
        else
        {
            record.GrnNumber = $"GRN-{DateTime.Now:yyyyMMddHHmmss}";
            record.PurchaseDate = DateTime.Now;
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO Purchases (GrnNumber, InvoiceNumber, SupplierName, PurchaseType, TotalAmount, PaidAmount, FlatDiscount, Remarks, PurchaseDate)
                VALUES ($grn, $inv, $sup, $type, $tot, $paid, $disc, $rem, $dt);
                SELECT last_insert_rowid();
                """;
            ins.Parameters.AddWithValue("$grn", record.GrnNumber);
            ins.Parameters.AddWithValue("$inv", record.InvoiceNumber.Trim());
            ins.Parameters.AddWithValue("$sup", record.SupplierName.Trim());
            ins.Parameters.AddWithValue("$type", record.PurchaseType);
            ins.Parameters.AddWithValue("$tot", (double)record.TotalAmount);
            ins.Parameters.AddWithValue("$paid", (double)record.PaidAmount);
            ins.Parameters.AddWithValue("$disc", (double)record.FlatDiscount);
            ins.Parameters.AddWithValue("$rem", record.Remarks ?? string.Empty);
            ins.Parameters.AddWithValue("$dt", record.PurchaseDate.ToString("O"));
            record.PurchaseId = Convert.ToInt32(ins.ExecuteScalar());
        }

        foreach (var line in record.Items)
        {
            using var itemCmd = conn.CreateCommand();
            itemCmd.Transaction = tx;
            itemCmd.CommandText = """
                INSERT INTO PurchaseItems (PurchaseId, MedicineId, MedicineName, PackSize, Packs, BonusUnits, TradePrice, SalePrice, DiscountPercent, TaxPercent, BatchNumber, ExpiryDate)
                VALUES ($pid, $mid, $mname, $ps, $pk, $bonus, $tp, $sp, $dp, $txp, $bno, $exp)
                """;
            itemCmd.Parameters.AddWithValue("$pid", record.PurchaseId);
            itemCmd.Parameters.AddWithValue("$mid", line.MedicineId);
            itemCmd.Parameters.AddWithValue("$mname", line.MedicineName);
            itemCmd.Parameters.AddWithValue("$ps", Math.Max(1, line.PackSize));
            itemCmd.Parameters.AddWithValue("$pk", (double)line.Packs);
            itemCmd.Parameters.AddWithValue("$bonus", line.BonusUnits);
            itemCmd.Parameters.AddWithValue("$tp", (double)line.TradePrice);
            itemCmd.Parameters.AddWithValue("$sp", (double)line.SalePrice);
            itemCmd.Parameters.AddWithValue("$dp", (double)line.DiscountPercent);
            itemCmd.Parameters.AddWithValue("$txp", (double)line.TaxPercent);
            itemCmd.Parameters.AddWithValue("$bno", line.BatchNumber ?? string.Empty);
            itemCmd.Parameters.AddWithValue("$exp", line.ExpiryDate.ToString("O"));
            itemCmd.ExecuteNonQuery();

            var looseQty = line.TotalLooseUnits;
            if (looseQty > 0)
            {
                var unitTradeCost = line.PackSize > 1 ? line.TradePrice / line.PackSize : line.TradePrice;
                var medStock = GetMedicineCurrentStock(conn, tx, line.MedicineId);
                AppendStockLedger(conn, tx, line.MedicineId, line.MedicineName, null, line.BatchNumber ?? string.Empty,
                    record.GrnNumber, "Purchase", looseQty, 0, medStock, Math.Round(unitTradeCost, 2),
                    $"GRN {record.InvoiceNumber} ({record.SupplierName.Trim()})", userId);
            }
        }

        // Post Purchase (Credit = Bill) and Payment (Debit = Paid) to SupplierLedger atomically
        if (record.TotalAmount > 0m)
        {
            AppendSupplierLedger(conn, tx, record.SupplierName.Trim(), record.GrnNumber, "Purchase",
                0m, record.TotalAmount, $"Invoice #{record.InvoiceNumber} ({record.PurchaseType})", userId);
        }
        if (record.PaidAmount > 0m)
        {
            AppendSupplierLedger(conn, tx, record.SupplierName.Trim(), record.GrnNumber, "Payment",
                record.PaidAmount, 0m, $"Paid on Invoice #{record.InvoiceNumber}", userId);
        }

        tx.Commit();
        CloudSyncClient.NotifyDataChanged("purchase");
        return new ServiceResult<PurchaseRecord>(true, record);
    }

    public List<PurchaseRecord> GetPurchaseHistory(int take = 100)
    {
        var list = new List<PurchaseRecord>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT PurchaseId, GrnNumber, InvoiceNumber, SupplierName, PurchaseType, TotalAmount, PaidAmount, FlatDiscount, Remarks, PurchaseDate FROM Purchases ORDER BY PurchaseId DESC LIMIT {take}";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new PurchaseRecord
            {
                PurchaseId = r.GetInt32(0),
                GrnNumber = r.GetString(1),
                InvoiceNumber = r.GetString(2),
                SupplierName = r.GetString(3),
                PurchaseType = r.GetString(4),
                TotalAmount = Convert.ToDecimal(r.GetDouble(5)),
                PaidAmount = Convert.ToDecimal(r.GetDouble(6)),
                FlatDiscount = Convert.ToDecimal(r.GetDouble(7)),
                Remarks = r.GetString(8),
                PurchaseDate = DateTime.Parse(r.GetString(9), CultureInfo.InvariantCulture)
            });
        }

        foreach (var p in list)
        {
            using var icmd = conn.CreateCommand();
            icmd.CommandText = "SELECT MedicineId, MedicineName, PackSize, Packs, BonusUnits, TradePrice, SalePrice, DiscountPercent, TaxPercent, BatchNumber, ExpiryDate FROM PurchaseItems WHERE PurchaseId = $pid";
            icmd.Parameters.AddWithValue("$pid", p.PurchaseId);
            using var ir = icmd.ExecuteReader();
            while (ir.Read())
            {
                p.Items.Add(new PurchaseLineDraft
                {
                    MedicineId = ir.GetInt32(0),
                    MedicineName = ir.GetString(1),
                    PackSize = ir.GetInt32(2),
                    Packs = Convert.ToDecimal(ir.GetDouble(3)),
                    BonusUnits = ir.GetInt32(4),
                    TradePrice = Convert.ToDecimal(ir.GetDouble(5)),
                    SalePrice = Convert.ToDecimal(ir.GetDouble(6)),
                    DiscountPercent = Convert.ToDecimal(ir.GetDouble(7)),
                    TaxPercent = Convert.ToDecimal(ir.GetDouble(8)),
                    BatchNumber = ir.GetString(9),
                    ExpiryDate = DateTime.Parse(ir.GetString(10), CultureInfo.InvariantCulture)
                });
            }
        }

        return list;
    }

    public async Task<List<PurchaseOrderItemRow>> GeneratePurchaseOrderRowsAsync(
        DermaDbContext db,
        PurchaseOrderMode mode,
        int minStock,
        int maxStock,
        DateTime salesFrom,
        DateTime salesTo,
        int projectionDays,
        bool includeZeroRequirement)
    {
        var meds = await db.Medicines.Where(m => m.IsActive).OrderBy(m => m.Name).ToListAsync();
        var metaMap = GetAllItemMetadata();

        var utcFrom = salesFrom.Date.ToUniversalTime();
        var utcTo = salesTo.Date.AddDays(1).ToUniversalTime();
        var dispensedTx = await db.StockTransactions
            .Where(t => t.TransactionType == StockTransactionType.Dispensed &&
                        t.TransactionDate >= utcFrom &&
                        t.TransactionDate < utcTo)
            .ToListAsync();

        var soldByMed = dispensedTx
            .GroupBy(t => t.MedicineId)
            .ToDictionary(g => g.Key, g => g.Sum(x => Math.Abs(x.Quantity)));

        var historyDays = Math.Max(1, (salesTo.Date - salesFrom.Date).Days + 1);
        var rows = new List<PurchaseOrderItemRow>();

        foreach (var m in meds)
        {
            metaMap.TryGetValue(m.MedicineId, out var meta);
            var reorder = meta?.ReorderLevel ?? Math.Max(m.MinStockLevel * 2, 20);
            var suggested = 0;
            var projected = 0;

            switch (mode)
            {
                case PurchaseOrderMode.ReorderLevel:
                    if (m.CurrentStock < reorder)
                        suggested = reorder - m.CurrentStock;
                    break;
                case PurchaseOrderMode.StockRange:
                    if (m.CurrentStock >= minStock && m.CurrentStock <= maxStock)
                        suggested = Math.Max(1, reorder - m.CurrentStock);
                    break;
                case PurchaseOrderMode.Manual:
                    suggested = 0;
                    break;
                case PurchaseOrderMode.SalesProjection:
                    soldByMed.TryGetValue(m.MedicineId, out var histSold);
                    var dailyRate = (decimal)histSold / historyDays;
                    projected = (int)Math.Ceiling(dailyRate * Math.Max(1, projectionDays));
                    suggested = Math.Max(0, projected - m.CurrentStock);
                    break;
            }

            if (mode != PurchaseOrderMode.Manual && !includeZeroRequirement && suggested <= 0)
                continue;

            rows.Add(new PurchaseOrderItemRow
            {
                MedicineId = m.MedicineId,
                MedicineName = m.Name,
                Supplier = m.Company ?? string.Empty,
                CurrentStock = m.CurrentStock,
                ReorderLevel = reorder,
                ProjectedSales = projected,
                SuggestedOrderQty = suggested,
                OrderQty = suggested,
                EstimatedUnitCost = m.PurchasePrice
            });
        }

        return rows;
    }

    public string SavePurchaseOrder(PurchaseOrderMode mode, IEnumerable<PurchaseOrderItemRow> rows)
    {
        var activeRows = rows.Where(r => r.OrderQty > 0).ToList();
        if (activeRows.Count == 0)
            throw new InvalidOperationException("No items with Order Qty > 0.");

        var poNumber = $"PO-{DateTime.Now:yyyyMMddHHmmss}";
        var total = activeRows.Sum(r => r.EstimatedTotal);

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO PurchaseOrders (PoNumber, Mode, CreatedAt, TotalEstimatedCost) VALUES ($po, $mode, $dt, $tot); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$po", poNumber);
        cmd.Parameters.AddWithValue("$mode", mode.ToString());
        cmd.Parameters.AddWithValue("$dt", DateTime.Now.ToString("O"));
        cmd.Parameters.AddWithValue("$tot", (double)total);
        var poId = Convert.ToInt32(cmd.ExecuteScalar());

        foreach (var r in activeRows)
        {
            using var icmd = conn.CreateCommand();
            icmd.Transaction = tx;
            icmd.CommandText = "INSERT INTO PurchaseOrderItems (PurchaseOrderId, MedicineId, MedicineName, Supplier, OrderQty, EstimatedUnitCost) VALUES ($poid, $mid, $name, $sup, $qty, $cost)";
            icmd.Parameters.AddWithValue("$poid", poId);
            icmd.Parameters.AddWithValue("$mid", r.MedicineId);
            icmd.Parameters.AddWithValue("$name", r.MedicineName);
            icmd.Parameters.AddWithValue("$sup", r.Supplier ?? string.Empty);
            icmd.Parameters.AddWithValue("$qty", r.OrderQty);
            icmd.Parameters.AddWithValue("$cost", (double)r.EstimatedUnitCost);
            icmd.ExecuteNonQuery();
        }

        tx.Commit();
        return poNumber;
    }

    public async Task<ServiceResult<string>> ProcessSaleReturnAsync(
        DermaDbContext db,
        int? originalInvoiceId,
        string originalBillNumber,
        bool isReceiptless,
        IEnumerable<SaleReturnLine> lines,
        string reason,
        int userId)
    {
        var toReturn = lines.Where(l => l.ReturnQuantity > 0).ToList();
        if (toReturn.Count == 0)
            return new ServiceResult<string>(false, ErrorMessage: "Enter at least one return quantity > 0.");

        foreach (var l in toReturn)
        {
            if (!isReceiptless && l.ReturnQuantity > l.SoldQuantity)
                return new ServiceResult<string>(false, ErrorMessage: $"Return qty ({l.ReturnQuantity}) exceeds sold qty ({l.SoldQuantity}) for {l.Description}.");
        }

        // Restore medicine stock & record StockTransaction(Returned)
        foreach (var l in toReturn.Where(x => x.MedicineId > 0))
        {
            var med = await db.Medicines.FindAsync(l.MedicineId);
            if (med is not null)
            {
                med.CurrentStock += l.ReturnQuantity;
                var latestBatch = await db.MedicineBatches
                    .Where(b => b.MedicineId == med.MedicineId)
                    .OrderByDescending(b => b.ExpiryDate)
                    .FirstOrDefaultAsync();
                if (latestBatch is not null)
                    latestBatch.QuantityRemaining += l.ReturnQuantity;

                db.StockTransactions.Add(new StockTransaction
                {
                    MedicineId = med.MedicineId,
                    BatchId = latestBatch?.BatchId,
                    TransactionType = StockTransactionType.Returned,
                    Quantity = l.ReturnQuantity,
                    TransactionDate = DateTime.UtcNow,
                    Notes = isReceiptless
                        ? $"Receipt-less Return: {reason}".Trim()
                        : $"Sale Return ({originalBillNumber}): {reason}".Trim(),
                    UserId = userId
                });
            }
        }

        await db.SaveChangesAsync();

        var returnNo = $"RET-{DateTime.Now:yyyyMMddHHmmss}";
        var totalRefund = toReturn.Sum(l => l.RefundAmount);

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO SaleReturns (ReturnNumber, OriginalInvoiceId, OriginalBillNumber, IsReceiptless, TotalRefund, Reason, ReturnedAt, UserId)
            VALUES ($rno, $oid, $obill, $rec, $tot, $rsn, $dt, $uid);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$rno", returnNo);
        cmd.Parameters.AddWithValue("$oid", (object?)originalInvoiceId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$obill", originalBillNumber ?? string.Empty);
        cmd.Parameters.AddWithValue("$rec", isReceiptless ? 1 : 0);
        cmd.Parameters.AddWithValue("$tot", (double)totalRefund);
        cmd.Parameters.AddWithValue("$rsn", reason ?? string.Empty);
        cmd.Parameters.AddWithValue("$dt", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$uid", userId);
        var returnId = Convert.ToInt32(cmd.ExecuteScalar());

        foreach (var l in toReturn)
        {
            using var icmd = conn.CreateCommand();
            icmd.Transaction = tx;
            icmd.CommandText = "INSERT INTO SaleReturnItems (SaleReturnId, MedicineId, Description, Quantity, UnitPrice) VALUES ($rid, $mid, $desc, $qty, $price)";
            icmd.Parameters.AddWithValue("$rid", returnId);
            icmd.Parameters.AddWithValue("$mid", l.MedicineId);
            icmd.Parameters.AddWithValue("$desc", l.Description);
            icmd.Parameters.AddWithValue("$qty", l.ReturnQuantity);
            icmd.Parameters.AddWithValue("$price", (double)l.UnitPrice);
            icmd.ExecuteNonQuery();

            if (l.MedicineId > 0)
            {
                var bal = GetMedicineCurrentStock(conn, tx, l.MedicineId);
                AppendStockLedger(conn, tx, l.MedicineId, l.Description, null, string.Empty,
                    returnNo, "PatientReturn", l.ReturnQuantity, 0, bal, l.UnitPrice,
                    isReceiptless ? $"Receipt-less Return: {reason}".Trim() : $"Sale Return ({originalBillNumber}): {reason}".Trim(),
                    userId);
            }
        }

        tx.Commit();
        CloudSyncClient.NotifyDataChanged("sale-return");
        return new ServiceResult<string>(true, returnNo);
    }

    public List<SupplierInfo> GetSuppliers()
    {
        var list = new List<SupplierInfo>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT SupplierId, Name, Phone, Company, Address, Notes, CreatedAt FROM Suppliers ORDER BY Name";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new SupplierInfo
            {
                SupplierId = r.GetInt32(0),
                Name = r.GetString(1),
                Phone = r.GetString(2),
                Company = r.GetString(3),
                Address = r.GetString(4),
                Notes = r.GetString(5),
                CreatedAt = DateTime.TryParse(r.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : DateTime.UtcNow
            });
        }
        return list;
    }

    public bool SupplierExists(string name, int excludeSupplierId = 0)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM Suppliers WHERE LOWER(Name) = LOWER($name) AND SupplierId != $eid";
        cmd.Parameters.AddWithValue("$name", name.Trim());
        cmd.Parameters.AddWithValue("$eid", excludeSupplierId);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    public void SaveSupplier(SupplierInfo supplier)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        if (supplier.SupplierId > 0)
        {
            cmd.CommandText = "UPDATE Suppliers SET Name=$n, Phone=$p, Company=$c, Address=$a, Notes=$no WHERE SupplierId=$id";
            cmd.Parameters.AddWithValue("$id", supplier.SupplierId);
        }
        else
        {
            cmd.CommandText = """
                INSERT INTO Suppliers (Name, Phone, Company, Address, Notes, CreatedAt)
                VALUES ($n, $p, $c, $a, $no, $dt)
                ON CONFLICT(Name) DO UPDATE SET Phone=$p, Company=$c, Address=$a, Notes=$no
                """;
            cmd.Parameters.AddWithValue("$dt", DateTime.UtcNow.ToString("O"));
        }
        cmd.Parameters.AddWithValue("$n", supplier.Name.Trim());
        cmd.Parameters.AddWithValue("$p", supplier.Phone?.Trim() ?? string.Empty);
        cmd.Parameters.AddWithValue("$c", supplier.Company?.Trim() ?? string.Empty);
        cmd.Parameters.AddWithValue("$a", supplier.Address?.Trim() ?? string.Empty);
        cmd.Parameters.AddWithValue("$no", supplier.Notes?.Trim() ?? string.Empty);
        cmd.ExecuteNonQuery();
        CloudSyncClient.NotifyDataChanged("supplier");
    }

    public void DeleteSupplier(int supplierId)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Suppliers WHERE SupplierId = $id";
        cmd.Parameters.AddWithValue("$id", supplierId);
        cmd.ExecuteNonQuery();
        CloudSyncClient.NotifyDataChanged("supplier-deleted");
    }

    public LicenseInfo GetLicenseInfo()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT IsActivated, LicenseKey, TrialStartUtc, TrialDays, MaxReceptionists, EnablePos, EnableInventory, EnableAppointments, EnableReports, IsClinicSetupComplete FROM LicenseConfig WHERE Id = 1";
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return new LicenseInfo();

        var info = new LicenseInfo
        {
            IsActivated = r.GetInt32(0) == 1,
            LicenseKey = r.GetString(1),
            TrialStartUtc = DateTime.TryParse(r.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : DateTime.UtcNow,
            TrialDays = r.GetInt32(3),
            MaxReceptionists = Math.Clamp(r.GetInt32(4), 1, 3),
            EnablePos = r.GetInt32(5) == 1,
            EnableInventory = r.GetInt32(6) == 1,
            EnableAppointments = r.GetInt32(7) == 1,
            EnableReports = r.GetInt32(8) == 1,
            IsClinicSetupComplete = r.GetInt32(9) == 1
        };

        if (info.IsActivated && LicenseKeyHelper.TryValidateKey(info.LicenseKey, out _, out _, out _, out _, out _, out var off, out var exp))
        {
            info.IsOfflineOnly = off;
            info.ExpiresUtc = exp;
        }
        return info;
    }

    public void SaveLicenseInfo(LicenseInfo info)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE LicenseConfig SET
                IsActivated = $act,
                LicenseKey = $key,
                MaxReceptionists = $rec,
                EnablePos = $pos,
                EnableInventory = $inv,
                EnableAppointments = $app,
                EnableReports = $rep,
                IsClinicSetupComplete = $setup
            WHERE Id = 1
            """;
        cmd.Parameters.AddWithValue("$act", info.IsActivated ? 1 : 0);
        cmd.Parameters.AddWithValue("$key", info.LicenseKey?.Trim() ?? string.Empty);
        cmd.Parameters.AddWithValue("$rec", Math.Clamp(info.MaxReceptionists, 1, 3));
        cmd.Parameters.AddWithValue("$pos", info.EnablePos ? 1 : 0);
        cmd.Parameters.AddWithValue("$inv", info.EnableInventory ? 1 : 0);
        cmd.Parameters.AddWithValue("$app", info.EnableAppointments ? 1 : 0);
        cmd.Parameters.AddWithValue("$rep", info.EnableReports ? 1 : 0);
        cmd.Parameters.AddWithValue("$setup", info.IsClinicSetupComplete ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public CloudSyncConfig GetCloudConfig()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT ServerUrl, Username, Password, ActiveToken, LastSyncUtc FROM CloudConfig WHERE Id = 1";
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return new CloudSyncConfig();

        var url = r.GetString(0);
        return new CloudSyncConfig
        {
            ServerUrl = string.IsNullOrWhiteSpace(url) ? "https://derma.devstackx.com" : url.Trim().TrimEnd('/'),
            Username = r.GetString(1),
            Password = r.GetString(2),
            ActiveToken = r.GetString(3),
            LastSyncUtc = r.IsDBNull(4) ? null : DateTime.TryParse(r.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var ls) ? ls : null
        };
    }

    public void SaveCloudConfig(CloudSyncConfig config)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE CloudConfig SET
                ServerUrl = $url,
                Username = $u,
                Password = $p,
                ActiveToken = $t,
                LastSyncUtc = $ls
            WHERE Id = 1
            """;
        cmd.Parameters.AddWithValue("$url", string.IsNullOrWhiteSpace(config.ServerUrl) ? "https://derma.devstackx.com" : config.ServerUrl.Trim().TrimEnd('/'));
        cmd.Parameters.AddWithValue("$u", config.Username?.Trim() ?? string.Empty);
        cmd.Parameters.AddWithValue("$p", config.Password ?? string.Empty);
        cmd.Parameters.AddWithValue("$t", config.ActiveToken?.Trim() ?? string.Empty);
        cmd.Parameters.AddWithValue("$ls", config.LastSyncUtc.HasValue ? config.LastSyncUtc.Value.ToString("O") : (object)DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public bool HasSeededCatalog(string expectedSource = "pak_medicines_v1")
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM CatalogSeedState WHERE Id = 1 AND SeedSource = $src";
        cmd.Parameters.AddWithValue("$src", expectedSource);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    public int CleanupLegacyEgDrugsCatalog()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        // Only clean up if legacy eg_drugs seed state exists or >10,000 unreferenced zero-stock rows exist
        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM CatalogSeedState WHERE Id = 1 AND SeedSource = '' AND ImportedCount > 5000";
        var isLegacyMarker = Convert.ToInt32(checkCmd.ExecuteScalar()) > 0;
        if (!isLegacyMarker)
        {
            using var cntCmd = conn.CreateCommand();
            cntCmd.CommandText = "SELECT COUNT(*) FROM Medicines WHERE CurrentStock = 0";
            if (Convert.ToInt32(cntCmd.ExecuteScalar()) < 10000)
                return 0;
        }

        using var tx = conn.BeginTransaction();

        using var delExtCmd = conn.CreateCommand();
        delExtCmd.Transaction = tx;
        delExtCmd.CommandText = """
            DELETE FROM ItemExtensions
            WHERE MedicineId IN (
                SELECT MedicineId FROM Medicines
                WHERE MedicineId > 5
                  AND CurrentStock = 0
                  AND MedicineId NOT IN (
                      SELECT DISTINCT MedicineId FROM MedicineBatches WHERE MedicineId IS NOT NULL
                      UNION SELECT DISTINCT MedicineId FROM InvoiceItems WHERE MedicineId IS NOT NULL
                      UNION SELECT DISTINCT MedicineId FROM StockTransactions WHERE MedicineId IS NOT NULL
                      UNION SELECT DISTINCT MedicineId FROM Prescriptions WHERE MedicineId IS NOT NULL
                  )
            );
            """;
        delExtCmd.ExecuteNonQuery();

        using var delMedCmd = conn.CreateCommand();
        delMedCmd.Transaction = tx;
        delMedCmd.CommandText = """
            DELETE FROM Medicines
            WHERE MedicineId > 5
              AND CurrentStock = 0
              AND MedicineId NOT IN (
                  SELECT DISTINCT MedicineId FROM MedicineBatches WHERE MedicineId IS NOT NULL
                  UNION SELECT DISTINCT MedicineId FROM InvoiceItems WHERE MedicineId IS NOT NULL
                  UNION SELECT DISTINCT MedicineId FROM StockTransactions WHERE MedicineId IS NOT NULL
                  UNION SELECT DISTINCT MedicineId FROM Prescriptions WHERE MedicineId IS NOT NULL
              );
            """;
        var deleted = delMedCmd.ExecuteNonQuery();
        tx.Commit();
        return deleted;
    }

    public void MarkCatalogSeeded(int importedCount, string seedSource = "pak_medicines_v1")
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO CatalogSeedState (Id, SeededAtUtc, ImportedCount, SeedSource)
            VALUES (1, $dt, $cnt, $src)
            ON CONFLICT(Id) DO UPDATE SET SeededAtUtc = $dt, ImportedCount = $cnt, SeedSource = $src
            """;
        cmd.Parameters.AddWithValue("$dt", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$cnt", importedCount);
        cmd.Parameters.AddWithValue("$src", seedSource);
        cmd.ExecuteNonQuery();
    }

    public Task<MedicineImportResult> BulkImportMedicinesAsync(
        IReadOnlyList<MedicineImportRow> rows,
        int preParseInvalidCount,
        IReadOnlyList<string> preParseErrors,
        int userId)
    {
        return Task.Run(() =>
        {
            var errors = new List<string>(preParseErrors);
            int invalid = preParseInvalidCount;
            int imported = 0;
            int updated = 0;
            int skipped = 0;

            using var conn = new SqliteConnection(_connectionString);
            conn.Open();

            // Load existing lookup maps in one fast pass
            var byBarcode = new Dictionary<string, (int Id, string Name, string? Generic, string? Company, string? Barcode, string Category, string Unit, decimal Buy, decimal Sell, int MinStock)>(StringComparer.OrdinalIgnoreCase);
            var byName = new Dictionary<string, (int Id, string Name, string? Generic, string? Company, string? Barcode, string Category, string Unit, decimal Buy, decimal Sell, int MinStock)>(StringComparer.OrdinalIgnoreCase);

            using (var readCmd = conn.CreateCommand())
            {
                readCmd.CommandText = "SELECT MedicineId, Name, GenericName, Company, Barcode, Category, Unit, PurchasePrice, SellingPrice, MinStockLevel FROM Medicines";
                using var r = readCmd.ExecuteReader();
                while (r.Read())
                {
                    var item = (
                        Id: r.GetInt32(0),
                        Name: r.GetString(1),
                        Generic: r.IsDBNull(2) ? null : r.GetString(2),
                        Company: r.IsDBNull(3) ? null : r.GetString(3),
                        Barcode: r.IsDBNull(4) ? null : r.GetString(4),
                        Category: r.GetString(5),
                        Unit: r.GetString(6),
                        Buy: Convert.ToDecimal(r.GetDouble(7)),
                        Sell: Convert.ToDecimal(r.GetDouble(8)),
                        MinStock: r.GetInt32(9));

                    byName[item.Name.Trim()] = item;
                    if (!string.IsNullOrWhiteSpace(item.Barcode))
                        byBarcode[item.Barcode.Trim()] = item;
                }
            }

            using var tx = conn.BeginTransaction();

            using var insertMedCmd = conn.CreateCommand();
            insertMedCmd.Transaction = tx;
            insertMedCmd.CommandText = """
                INSERT INTO Medicines (Name, GenericName, Company, Barcode, Category, Unit, MinStockLevel, PurchasePrice, SellingPrice, CurrentStock, IsActive, CreatedAt)
                VALUES ($name, $gen, $comp, $bar, $cat, $unit, $min, $buy, $sell, 0, 1, $now);
                SELECT last_insert_rowid();
                """;
            var pInsName = insertMedCmd.Parameters.Add("$name", SqliteType.Text);
            var pInsGen = insertMedCmd.Parameters.Add("$gen", SqliteType.Text);
            var pInsComp = insertMedCmd.Parameters.Add("$comp", SqliteType.Text);
            var pInsBar = insertMedCmd.Parameters.Add("$bar", SqliteType.Text);
            var pInsCat = insertMedCmd.Parameters.Add("$cat", SqliteType.Text);
            var pInsUnit = insertMedCmd.Parameters.Add("$unit", SqliteType.Text);
            var pInsMin = insertMedCmd.Parameters.Add("$min", SqliteType.Integer);
            var pInsBuy = insertMedCmd.Parameters.Add("$buy", SqliteType.Real);
            var pInsSell = insertMedCmd.Parameters.Add("$sell", SqliteType.Real);
            var pInsNow = insertMedCmd.Parameters.Add("$now", SqliteType.Text);
            insertMedCmd.Prepare();

            using var updateMedCmd = conn.CreateCommand();
            updateMedCmd.Transaction = tx;
            updateMedCmd.CommandText = """
                UPDATE Medicines SET
                    GenericName = $gen,
                    Company = $comp,
                    Barcode = $bar,
                    Category = $cat,
                    Unit = $unit,
                    MinStockLevel = $min,
                    PurchasePrice = $buy,
                    SellingPrice = $sell
                WHERE MedicineId = $id
                """;
            var pUpdId = updateMedCmd.Parameters.Add("$id", SqliteType.Integer);
            var pUpdGen = updateMedCmd.Parameters.Add("$gen", SqliteType.Text);
            var pUpdComp = updateMedCmd.Parameters.Add("$comp", SqliteType.Text);
            var pUpdBar = updateMedCmd.Parameters.Add("$bar", SqliteType.Text);
            var pUpdCat = updateMedCmd.Parameters.Add("$cat", SqliteType.Text);
            var pUpdUnit = updateMedCmd.Parameters.Add("$unit", SqliteType.Text);
            var pUpdMin = updateMedCmd.Parameters.Add("$min", SqliteType.Integer);
            var pUpdBuy = updateMedCmd.Parameters.Add("$buy", SqliteType.Real);
            var pUpdSell = updateMedCmd.Parameters.Add("$sell", SqliteType.Real);
            updateMedCmd.Prepare();

            using var metaCmd = conn.CreateCommand();
            metaCmd.Transaction = tx;
            metaCmd.CommandText = """
                INSERT INTO ItemExtensions (MedicineId, PackSize, AverageCost)
                VALUES ($mid, $ps, $cost)
                ON CONFLICT(MedicineId) DO UPDATE SET PackSize = $ps
                """;
            var pMetaMid = metaCmd.Parameters.Add("$mid", SqliteType.Integer);
            var pMetaPs = metaCmd.Parameters.Add("$ps", SqliteType.Integer);
            var pMetaCost = metaCmd.Parameters.Add("$cost", SqliteType.Real);
            metaCmd.Prepare();

            using var batchCmd = conn.CreateCommand();
            batchCmd.Transaction = tx;
            batchCmd.CommandText = """
                INSERT INTO MedicineBatches (MedicineId, BatchNumber, ExpiryDate, PurchaseDate, QuantityRemaining, PurchasePrice, Supplier)
                VALUES ($mid, $bno, $exp, $now, $qty, $buy, $sup);
                UPDATE Medicines SET CurrentStock = CurrentStock + $qty WHERE MedicineId = $mid;
                INSERT INTO StockTransactions (MedicineId, BatchId, TransactionType, Quantity, TransactionDate, Notes, UserId)
                VALUES ($mid, last_insert_rowid(), 1, $qty, $now, 'Bulk import', $uid);
                """;
            var pBatMid = batchCmd.Parameters.Add("$mid", SqliteType.Integer);
            var pBatNo = batchCmd.Parameters.Add("$bno", SqliteType.Text);
            var pBatExp = batchCmd.Parameters.Add("$exp", SqliteType.Text);
            var pBatNow = batchCmd.Parameters.Add("$now", SqliteType.Text);
            var pBatQty = batchCmd.Parameters.Add("$qty", SqliteType.Integer);
            var pBatBuy = batchCmd.Parameters.Add("$buy", SqliteType.Real);
            var pBatSup = batchCmd.Parameters.Add("$sup", SqliteType.Text);
            var pBatUid = batchCmd.Parameters.Add("$uid", SqliteType.Integer);
            batchCmd.Prepare();

            var nowIso = DateTime.UtcNow.ToString("O");

            foreach (var row in rows)
            {
                try
                {
                    var name = row.Name.Trim();
                    var barcode = string.IsNullOrWhiteSpace(row.Barcode) ? null : row.Barcode.Trim();
                    var generic = string.IsNullOrWhiteSpace(row.GenericName) ? null : row.GenericName.Trim();
                    var company = string.IsNullOrWhiteSpace(row.Company) ? null : row.Company.Trim();
                    var category = string.IsNullOrWhiteSpace(row.Category) ? "Medicine" : row.Category.Trim();
                    var unit = string.IsNullOrWhiteSpace(row.Unit) ? "Pcs" : row.Unit.Trim();
                    var minStock = row.MinStockLevel > 0 ? row.MinStockLevel : 10;

                    (int Id, string Name, string? Generic, string? Company, string? Barcode, string Category, string Unit, decimal Buy, decimal Sell, int MinStock) existing = default;
                    bool found = false;
                    if (barcode is not null && byBarcode.TryGetValue(barcode, out existing))
                        found = true;
                    else if (byName.TryGetValue(name, out existing))
                        found = true;

                    int medId;
                    decimal effectiveBuy = row.PurchasePrice;

                    if (!found)
                    {
                        pInsName.Value = name;
                        pInsGen.Value = (object?)generic ?? DBNull.Value;
                        pInsComp.Value = (object?)company ?? DBNull.Value;
                        pInsBar.Value = (object?)barcode ?? DBNull.Value;
                        pInsCat.Value = category;
                        pInsUnit.Value = unit;
                        pInsMin.Value = minStock;
                        pInsBuy.Value = (double)row.PurchasePrice;
                        pInsSell.Value = (double)row.SellingPrice;
                        pInsNow.Value = nowIso;

                        medId = Convert.ToInt32(insertMedCmd.ExecuteScalar());
                        var insertedItem = (medId, name, generic, company, barcode, category, unit, row.PurchasePrice, row.SellingPrice, minStock);
                        byName[name] = insertedItem;
                        if (barcode is not null)
                            byBarcode[barcode] = insertedItem;
                        imported++;
                    }
                    else
                    {
                        medId = existing.Id;
                        var newGen = generic ?? existing.Generic;
                        var newComp = company ?? existing.Company;
                        var newBar = barcode ?? existing.Barcode;
                        var newCat = string.IsNullOrWhiteSpace(row.Category) ? existing.Category : category;
                        var newUnit = string.IsNullOrWhiteSpace(row.Unit) ? existing.Unit : unit;
                        var newBuy = row.PurchasePrice > 0 ? row.PurchasePrice : existing.Buy;
                        var newSell = row.SellingPrice > 0 ? row.SellingPrice : existing.Sell;
                        var newMin = row.MinStockLevel > 0 ? row.MinStockLevel : existing.MinStock;
                        effectiveBuy = newBuy;

                        bool changed =
                            !string.Equals(newGen, existing.Generic, StringComparison.Ordinal) ||
                            !string.Equals(newComp, existing.Company, StringComparison.Ordinal) ||
                            !string.Equals(newBar, existing.Barcode, StringComparison.Ordinal) ||
                            !string.Equals(newCat, existing.Category, StringComparison.Ordinal) ||
                            !string.Equals(newUnit, existing.Unit, StringComparison.Ordinal) ||
                            newBuy != existing.Buy ||
                            newSell != existing.Sell ||
                            newMin != existing.MinStock;

                        if (changed)
                        {
                            pUpdId.Value = medId;
                            pUpdGen.Value = (object?)newGen ?? DBNull.Value;
                            pUpdComp.Value = (object?)newComp ?? DBNull.Value;
                            pUpdBar.Value = (object?)newBar ?? DBNull.Value;
                            pUpdCat.Value = newCat;
                            pUpdUnit.Value = newUnit;
                            pUpdMin.Value = newMin;
                            pUpdBuy.Value = (double)newBuy;
                            pUpdSell.Value = (double)newSell;
                            updateMedCmd.ExecuteNonQuery();

                            var updatedItem = (medId, existing.Name, newGen, newComp, newBar, newCat, newUnit, newBuy, newSell, newMin);
                            byName[existing.Name.Trim()] = updatedItem;
                            if (!string.IsNullOrWhiteSpace(newBar))
                                byBarcode[newBar] = updatedItem;
                            updated++;
                        }
                        else if (row.StockQuantity <= 0)
                        {
                            skipped++;
                        }
                    }

                    if (row.PackSize > 1)
                    {
                        pMetaMid.Value = medId;
                        pMetaPs.Value = row.PackSize;
                        pMetaCost.Value = (double)effectiveBuy;
                        metaCmd.ExecuteNonQuery();
                    }

                    if (row.StockQuantity > 0)
                    {
                        pBatMid.Value = medId;
                        pBatNo.Value = string.IsNullOrWhiteSpace(row.BatchNumber)
                            ? $"IMP-{DateTime.UtcNow:yyyyMMdd}-{row.RowNumber}"
                            : row.BatchNumber.Trim();
                        pBatExp.Value = (row.ExpiryDate ?? DateTime.Today.AddMonths(12)).ToString("O");
                        pBatNow.Value = nowIso;
                        pBatQty.Value = row.StockQuantity;
                        pBatBuy.Value = (double)effectiveBuy;
                        pBatSup.Value = (object?)company ?? DBNull.Value;
                        pBatUid.Value = userId;
                        batchCmd.ExecuteNonQuery();

                        if (found && updated == 0)
                            updated++;
                    }
                }
                catch (Exception ex)
                {
                    invalid++;
                    errors.Add($"Row {row.RowNumber} ({row.Name}): {ex.Message}");
                }
            }

            tx.Commit();

            if (imported > 0 || updated > 0)
                CloudSyncClient.NotifyDataChanged("medicine-bulk-import");

            return new MedicineImportResult(rows.Count + preParseInvalidCount, imported, updated, skipped, invalid, errors);
        });
    }

    // ==================== ATOMIC STOCK & SUPPLIER LEDGERS + PROCEDURE RECIPES ====================

    private static int GetMedicineCurrentStock(SqliteConnection conn, SqliteTransaction tx, int medicineId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT CurrentStock FROM Medicines WHERE MedicineId = $id";
        cmd.Parameters.AddWithValue("$id", medicineId);
        var val = cmd.ExecuteScalar();
        return val is null || val == DBNull.Value ? 0 : Convert.ToInt32(val);
    }

    private static void AppendStockLedger(
        SqliteConnection conn,
        SqliteTransaction tx,
        int medicineId,
        string medicineName,
        int? batchId,
        string batchNumber,
        string refNumber,
        string entryType,
        int qtyIn,
        int qtyOut,
        int runningBalance,
        decimal unitCost,
        string notes,
        int userId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO StockLedger (MedicineId, MedicineName, BatchId, BatchNumber, EntryDateUtc, RefNumber, EntryType, QtyIn, QtyOut, RunningBalance, UnitCost, Notes, UserId)
            VALUES ($mid, $mname, $bid, $bno, $dt, $ref, $type, $in, $out, $bal, $cost, $notes, $uid);
            """;
        cmd.Parameters.AddWithValue("$mid", medicineId);
        cmd.Parameters.AddWithValue("$mname", medicineName ?? string.Empty);
        cmd.Parameters.AddWithValue("$bid", (object?)batchId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$bno", batchNumber ?? string.Empty);
        cmd.Parameters.AddWithValue("$dt", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$ref", refNumber ?? string.Empty);
        cmd.Parameters.AddWithValue("$type", entryType);
        cmd.Parameters.AddWithValue("$in", Math.Max(0, qtyIn));
        cmd.Parameters.AddWithValue("$out", Math.Max(0, qtyOut));
        cmd.Parameters.AddWithValue("$bal", runningBalance);
        cmd.Parameters.AddWithValue("$cost", (double)unitCost);
        cmd.Parameters.AddWithValue("$notes", notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$uid", userId);
        cmd.ExecuteNonQuery();
    }

    private static decimal GetLatestSupplierBalance(SqliteConnection conn, SqliteTransaction tx, string supplierName)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT RunningBalance FROM SupplierLedger WHERE LOWER(SupplierName) = LOWER($sup) ORDER BY SupplierLedgerId DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$sup", supplierName.Trim());
        var val = cmd.ExecuteScalar();
        return val is null || val == DBNull.Value ? 0m : Convert.ToDecimal(val);
    }

    private static void AppendSupplierLedger(
        SqliteConnection conn,
        SqliteTransaction tx,
        string supplierName,
        string refNumber,
        string entryType,
        decimal debit,
        decimal credit,
        string notes,
        int userId)
    {
        if (string.IsNullOrWhiteSpace(supplierName)) return;
        var sup = supplierName.Trim();
        var prevBal = GetLatestSupplierBalance(conn, tx, sup);
        var nextBal = prevBal + credit - debit;

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO SupplierLedger (SupplierName, EntryDateUtc, RefNumber, EntryType, Debit, Credit, RunningBalance, Notes, UserId)
            VALUES ($sup, $dt, $ref, $type, $dr, $cr, $bal, $notes, $uid);
            """;
        cmd.Parameters.AddWithValue("$sup", sup);
        cmd.Parameters.AddWithValue("$dt", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$ref", refNumber ?? string.Empty);
        cmd.Parameters.AddWithValue("$type", entryType);
        cmd.Parameters.AddWithValue("$dr", (double)debit);
        cmd.Parameters.AddWithValue("$cr", (double)credit);
        cmd.Parameters.AddWithValue("$bal", (double)nextBal);
        cmd.Parameters.AddWithValue("$notes", notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$uid", userId);
        cmd.ExecuteNonQuery();
    }

    public async Task<ServiceResult<MedicineBatch>> RecordOpeningStockAsync(
        IInventoryService inventoryService,
        int medicineId,
        string batchNumber,
        DateTime expiryDate,
        int quantityBaseUnits,
        decimal unitCost,
        decimal unitSalePrice,
        string supplier,
        string notes,
        int userId)
    {
        var res = await inventoryService.AddStockPurchaseAsync(
            medicineId, batchNumber, expiryDate, quantityBaseUnits, unitCost, unitSalePrice,
            supplier, string.IsNullOrWhiteSpace(notes) ? "Opening Stock" : notes, userId);

        if (!res.Success || res.Data is null) return res;

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();
        var refNo = $"OPEN-{DateTime.Now:yyyyMMddHHmmss}";
        var curStock = GetMedicineCurrentStock(conn, tx, medicineId);
        var medName = res.Data.Medicine?.Name ?? $"Medicine #{medicineId}";
        AppendStockLedger(conn, tx, medicineId, medName, res.Data.BatchId, batchNumber, refNo, "Opening",
            quantityBaseUnits, 0, curStock, unitCost,
            string.IsNullOrWhiteSpace(notes) ? "Opening Stock Entry" : notes, userId);
        tx.Commit();
        return res;
    }

    public async Task<ServiceResult<Medicine>> RecordControlledAdjustmentOrReturnAsync(
        IInventoryService inventoryService,
        int medicineId,
        StockTransactionType type,
        int quantity,
        string supplierName,
        string notes,
        int userId)
    {
        if (string.IsNullOrWhiteSpace(notes))
            return new ServiceResult<Medicine>(false, ErrorMessage: "A reason / note is mandatory for stock adjustments and returns.");

        var res = await inventoryService.AdjustOrDispenseAsync(medicineId, type, quantity, notes, userId);
        if (!res.Success || res.Data is null) return res;

        var med = res.Data;
        var unitCost = GetItemMetadata(medicineId, med.PurchasePrice).AverageCost;
        if (unitCost <= 0m) unitCost = med.PurchasePrice;

        var entryType = type switch
        {
            StockTransactionType.Returned => "SupplierReturn",
            StockTransactionType.Expired => "Expired",
            StockTransactionType.Dispensed => "Dispensed",
            _ => "Adjustment"
        };
        var refNo = $"{entryType.ToUpperInvariant()[..Math.Min(4, entryType.Length)]}-{DateTime.Now:yyyyMMddHHmmss}";

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();
        AppendStockLedger(conn, tx, medicineId, med.Name, null, string.Empty, refNo, entryType,
            0, quantity, med.CurrentStock, unitCost, notes.Trim(), userId);

        if (type == StockTransactionType.Returned)
        {
            var sup = string.IsNullOrWhiteSpace(supplierName) ? (med.Company ?? "Unspecified") : supplierName.Trim();
            var returnVal = Math.Round(quantity * unitCost, 2);
            AppendSupplierLedger(conn, tx, sup, refNo, "PurchaseReturn",
                returnVal, 0m, $"Returned {quantity} x {med.Name}: {notes.Trim()}", userId);
        }

        tx.Commit();
        return res;
    }

    public void RecordSupplierPayment(string supplierName, decimal amount, string refNumber, string notes, int userId)
    {
        if (string.IsNullOrWhiteSpace(supplierName) || amount <= 0m) return;
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();
        var rno = string.IsNullOrWhiteSpace(refNumber) ? $"PAY-{DateTime.Now:yyyyMMddHHmmss}" : refNumber.Trim();
        AppendSupplierLedger(conn, tx, supplierName.Trim(), rno, "Payment", amount, 0m,
            string.IsNullOrWhiteSpace(notes) ? "Supplier Payment" : notes.Trim(), userId);
        tx.Commit();
        CloudSyncClient.NotifyDataChanged("supplier-payment");
    }

    public void LogSaleMovements(string billNumber, IEnumerable<(int MedicineId, string Name, int Qty, decimal UnitCost)> items, string entryType, int userId)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();
        foreach (var item in items)
        {
            if (item.MedicineId <= 0 || item.Qty <= 0) continue;
            var bal = GetMedicineCurrentStock(conn, tx, item.MedicineId);
            AppendStockLedger(conn, tx, item.MedicineId, item.Name, null, string.Empty,
                billNumber, entryType, 0, item.Qty, bal, item.UnitCost, $"{entryType} on {billNumber}", userId);
        }
        tx.Commit();
    }

    public List<ProcedureRecipeItem> GetProcedureRecipes(int? serviceId = null)
    {
        var list = new List<ProcedureRecipeItem>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = serviceId.HasValue
            ? "SELECT RecipeId, ServiceId, ServiceName, MedicineId, MedicineName, QuantityPerProcedure FROM ProcedureRecipes WHERE ServiceId = $sid ORDER BY ServiceName, MedicineName"
            : "SELECT RecipeId, ServiceId, ServiceName, MedicineId, MedicineName, QuantityPerProcedure FROM ProcedureRecipes ORDER BY ServiceName, MedicineName";
        if (serviceId.HasValue)
            cmd.Parameters.AddWithValue("$sid", serviceId.Value);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ProcedureRecipeItem(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetInt32(3), r.GetString(4), r.GetInt32(5)));
        }
        return list;
    }

    public void SaveProcedureRecipe(int serviceId, string serviceName, int medicineId, string medicineName, int qtyPerProcedure)
    {
        if (serviceId <= 0 || medicineId <= 0 || qtyPerProcedure <= 0) return;
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ProcedureRecipes (ServiceId, ServiceName, MedicineId, MedicineName, QuantityPerProcedure)
            VALUES ($sid, $sname, $mid, $mname, $qty);
            """;
        cmd.Parameters.AddWithValue("$sid", serviceId);
        cmd.Parameters.AddWithValue("$sname", serviceName ?? string.Empty);
        cmd.Parameters.AddWithValue("$mid", medicineId);
        cmd.Parameters.AddWithValue("$mname", medicineName ?? string.Empty);
        cmd.Parameters.AddWithValue("$qty", qtyPerProcedure);
        cmd.ExecuteNonQuery();
    }

    public void DeleteProcedureRecipe(int recipeId)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ProcedureRecipes WHERE RecipeId = $id";
        cmd.Parameters.AddWithValue("$id", recipeId);
        cmd.ExecuteNonQuery();
    }

    public async Task DeductProcedureConsumablesAsync(
        IInventoryService inventoryService,
        IEnumerable<(int ServiceId, string ServiceName, int Qty)> serviceItems,
        string billNumber,
        int userId)
    {
        var recipes = GetProcedureRecipes();
        if (recipes.Count == 0) return;

        var ledgerRows = new List<(int MedicineId, string Name, int Qty, decimal UnitCost)>();
        foreach (var svc in serviceItems)
        {
            if (svc.ServiceId <= 0 || svc.Qty <= 0) continue;
            foreach (var rec in recipes.Where(r => r.ServiceId == svc.ServiceId))
            {
                var totalQty = rec.QuantityPerProcedure * svc.Qty;
                if (totalQty <= 0) continue;
                var res = await inventoryService.AdjustOrDispenseAsync(
                    rec.MedicineId,
                    StockTransactionType.Dispensed,
                    totalQty,
                    $"Procedure '{svc.ServiceName}' on {billNumber}",
                    userId);
                if (res.Success && res.Data is not null)
                {
                    var cost = GetItemMetadata(rec.MedicineId, res.Data.PurchasePrice).AverageCost;
                    if (cost <= 0m) cost = res.Data.PurchasePrice;
                    ledgerRows.Add((rec.MedicineId, res.Data.Name, totalQty, cost));
                }
            }
        }

        if (ledgerRows.Count > 0)
            LogSaleMovements(billNumber, ledgerRows, "Procedure", userId);
    }

    public List<StockLedgerEntry> GetStockLedgerEntries(DateTime from, DateTime to, int? medicineId = null, string? batchFilter = null)
    {
        var list = new List<StockLedgerEntry>();
        var utcFrom = from.Date.ToUniversalTime().ToString("O");
        var utcTo = to.Date.AddDays(1).ToUniversalTime().ToString("O");

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT LedgerId, MedicineId, MedicineName, BatchId, BatchNumber, EntryDateUtc, RefNumber, EntryType, QtyIn, QtyOut, RunningBalance, UnitCost, Notes
            FROM StockLedger
            WHERE EntryDateUtc >= $from AND EntryDateUtc < $to
              AND ($mid IS NULL OR MedicineId = $mid)
            ORDER BY LedgerId DESC
            LIMIT 500
            """;
        cmd.Parameters.AddWithValue("$from", utcFrom);
        cmd.Parameters.AddWithValue("$to", utcTo);
        cmd.Parameters.AddWithValue("$mid", (object?)medicineId ?? DBNull.Value);

        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var bno = r.GetString(4);
            if (!string.IsNullOrWhiteSpace(batchFilter) && !bno.Contains(batchFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            var dt = DateTime.TryParse(r.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed.ToLocalTime()
                : DateTime.Now;
            list.Add(new StockLedgerEntry(
                r.GetInt32(0),
                r.GetInt32(1),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetInt32(3),
                bno,
                dt,
                r.GetString(6),
                r.GetString(7),
                r.GetInt32(8),
                r.GetInt32(9),
                r.GetInt32(10),
                Convert.ToDecimal(r.GetDouble(11)),
                r.GetString(12)));
        }
        return list;
    }

    public List<SupplierLedgerEntry> GetSupplierLedgerEntries(DateTime from, DateTime to, string? supplierFilter = null)
    {
        var list = new List<SupplierLedgerEntry>();
        var utcFrom = from.Date.ToUniversalTime().ToString("O");
        var utcTo = to.Date.AddDays(1).ToUniversalTime().ToString("O");

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT SupplierLedgerId, SupplierName, EntryDateUtc, RefNumber, EntryType, Debit, Credit, RunningBalance, Notes
            FROM SupplierLedger
            WHERE EntryDateUtc >= $from AND EntryDateUtc < $to
            ORDER BY SupplierLedgerId DESC
            LIMIT 500
            """;
        cmd.Parameters.AddWithValue("$from", utcFrom);
        cmd.Parameters.AddWithValue("$to", utcTo);

        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var sup = r.GetString(1);
            if (!string.IsNullOrWhiteSpace(supplierFilter) && !sup.Contains(supplierFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            var dt = DateTime.TryParse(r.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed.ToLocalTime()
                : DateTime.Now;
            list.Add(new SupplierLedgerEntry(
                r.GetInt32(0),
                sup,
                dt,
                r.GetString(3),
                r.GetString(4),
                Convert.ToDecimal(r.GetDouble(5)),
                Convert.ToDecimal(r.GetDouble(6)),
                Convert.ToDecimal(r.GetDouble(7)),
                r.GetString(8)));
        }
        return list;
    }

    public List<SupplierPayableSummary> GetSupplierPayableSummaries(string? supplierFilter = null)
    {
        var map = new Dictionary<string, (decimal Purchases, decimal Paid, decimal Returns)>(StringComparer.OrdinalIgnoreCase);
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT SupplierName, EntryType, Debit, Credit FROM SupplierLedger";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var sup = r.GetString(0);
            if (!string.IsNullOrWhiteSpace(supplierFilter) && !sup.Contains(supplierFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;
            var type = r.GetString(1);
            var dr = Convert.ToDecimal(r.GetDouble(2));
            var cr = Convert.ToDecimal(r.GetDouble(3));
            map.TryGetValue(sup, out var cur);
            if (type == "Purchase") cur.Purchases += cr;
            else if (type == "Payment") cur.Paid += dr;
            else if (type == "PurchaseReturn") cur.Returns += dr;
            map[sup] = cur;
        }

        return map
            .Select(kvp => new SupplierPayableSummary(
                kvp.Key,
                kvp.Value.Purchases,
                kvp.Value.Paid,
                kvp.Value.Returns,
                Math.Max(0m, kvp.Value.Purchases - kvp.Value.Paid - kvp.Value.Returns)))
            .OrderByDescending(x => x.RemainingPayable)
            .ThenByDescending(x => x.TotalPurchases)
            .ToList();
    }
}
