using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.Helpers;

public record MedicineImportRow(
    int RowNumber,
    string Name,
    string? GenericName,
    string Category,
    string Unit,
    string? Company,
    string? Barcode,
    decimal PurchasePrice,
    decimal SellingPrice,
    int StockQuantity,
    int MinStockLevel,
    string? BatchNumber,
    DateTime? ExpiryDate);

public record MedicineImportResult(
    int TotalRows,
    int Imported,
    int Updated,
    int Skipped,
    int Invalid,
    IReadOnlyList<string> Errors)
{
    public string SummaryText =>
        $"Import complete ({TotalRows} rows): {Imported} imported, {Updated} updated, {Skipped} skipped, {Invalid} invalid." +
        (Errors.Count > 0 ? $" First issues: {string.Join(" | ", Errors.Take(3))}" : string.Empty);
}

public static class MedicineBulkImporter
{
    public const string CsvTemplateContent =
        "name,generic_name,category,unit,company,barcode,purchase_price,selling_price,stock_quantity,min_stock_level,batch_number,expiry_date\n" +
        "Cetirizine 10mg,Cetirizine Hydrochloride,Tablet,Tablet,GSK,896100100101,8.50,12.00,100,20,BATCH-CET-01,2027-12-31\n" +
        "Hydrocortisone 1% Cream,Hydrocortisone,Cream,Tube,Atco Labs,896100100102,110.00,160.00,40,10,BATCH-HC-01,2027-09-30\n" +
        "Adapalene 0.1% Gel,Adapalene,Gel,Tube,Galderma,896100100103,450.00,620.00,25,5,BATCH-ADP-01,2027-06-30\n";

    public static async Task<MedicineImportResult> ImportFileAsync(
        string filePath,
        IInventoryService inventoryService,
        int userId)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var content = await File.ReadAllTextAsync(filePath, Encoding.UTF8);

        var (rows, parseErrors) = ext switch
        {
            ".json" => ParseJson(content),
            ".csv" => ParseCsv(content),
            _ => throw new InvalidOperationException("Unsupported file format. Please select a .csv or .json file.")
        };

        var errors = new List<string>(parseErrors);
        int invalid = parseErrors.Count;
        int imported = 0;
        int updated = 0;
        int skipped = 0;

        var existing = (await inventoryService.GetMedicinesAsync(includeInactive: true)).ToList();
        var byBarcode = existing
            .Where(m => !string.IsNullOrWhiteSpace(m.Barcode))
            .GroupBy(m => m.Barcode!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var byName = existing
            .GroupBy(m => m.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            Medicine? match = null;
            if (!string.IsNullOrWhiteSpace(row.Barcode))
                byBarcode.TryGetValue(row.Barcode.Trim(), out match);
            if (match is null)
                byName.TryGetValue(row.Name.Trim(), out match);

            if (match is null)
            {
                var med = new Medicine
                {
                    Name = row.Name.Trim(),
                    GenericName = string.IsNullOrWhiteSpace(row.GenericName) ? null : row.GenericName.Trim(),
                    Category = string.IsNullOrWhiteSpace(row.Category) ? "Tablet" : row.Category.Trim(),
                    Unit = string.IsNullOrWhiteSpace(row.Unit) ? "Tablet" : row.Unit.Trim(),
                    Company = string.IsNullOrWhiteSpace(row.Company) ? null : row.Company.Trim(),
                    Barcode = string.IsNullOrWhiteSpace(row.Barcode) ? null : row.Barcode.Trim(),
                    PurchasePrice = row.PurchasePrice,
                    SellingPrice = row.SellingPrice,
                    MinStockLevel = row.MinStockLevel > 0 ? row.MinStockLevel : 10,
                    IsActive = true
                };

                var saveRes = await inventoryService.SaveMedicineAsync(med);
                if (!saveRes.Success || saveRes.Data is null)
                {
                    invalid++;
                    errors.Add($"Row {row.RowNumber} ({row.Name}): {saveRes.ErrorMessage}");
                    continue;
                }

                match = saveRes.Data;
                byName[match.Name.Trim()] = match;
                if (!string.IsNullOrWhiteSpace(match.Barcode))
                    byBarcode[match.Barcode.Trim()] = match;
                imported++;
            }
            else
            {
                bool changed = false;
                if (!string.IsNullOrWhiteSpace(row.GenericName) && !string.Equals(match.GenericName, row.GenericName.Trim(), StringComparison.Ordinal))
                { match.GenericName = row.GenericName.Trim(); changed = true; }
                if (!string.IsNullOrWhiteSpace(row.Company) && !string.Equals(match.Company, row.Company.Trim(), StringComparison.Ordinal))
                { match.Company = row.Company.Trim(); changed = true; }
                if (!string.IsNullOrWhiteSpace(row.Barcode) && !string.Equals(match.Barcode, row.Barcode.Trim(), StringComparison.Ordinal))
                { match.Barcode = row.Barcode.Trim(); changed = true; }
                if (!string.IsNullOrWhiteSpace(row.Category) && !string.Equals(match.Category, row.Category.Trim(), StringComparison.Ordinal))
                { match.Category = row.Category.Trim(); changed = true; }
                if (!string.IsNullOrWhiteSpace(row.Unit) && !string.Equals(match.Unit, row.Unit.Trim(), StringComparison.Ordinal))
                { match.Unit = row.Unit.Trim(); changed = true; }
                if (row.PurchasePrice > 0 && match.PurchasePrice != row.PurchasePrice)
                { match.PurchasePrice = row.PurchasePrice; changed = true; }
                if (row.SellingPrice > 0 && match.SellingPrice != row.SellingPrice)
                { match.SellingPrice = row.SellingPrice; changed = true; }
                if (row.MinStockLevel > 0 && match.MinStockLevel != row.MinStockLevel)
                { match.MinStockLevel = row.MinStockLevel; changed = true; }

                if (changed)
                {
                    var updRes = await inventoryService.SaveMedicineAsync(match);
                    if (!updRes.Success)
                    {
                        invalid++;
                        errors.Add($"Row {row.RowNumber} ({row.Name}): {updRes.ErrorMessage}");
                        continue;
                    }
                    updated++;
                }
                else if (row.StockQuantity <= 0)
                {
                    skipped++;
                }
            }

            if (row.StockQuantity > 0 && match is not null)
            {
                var batchNo = string.IsNullOrWhiteSpace(row.BatchNumber)
                    ? $"IMP-{DateTime.UtcNow:yyyyMMdd}-{row.RowNumber}"
                    : row.BatchNumber.Trim();
                var expiry = row.ExpiryDate ?? DateTime.Today.AddMonths(12);
                var stockRes = await inventoryService.AddStockPurchaseAsync(
                    match.MedicineId,
                    batchNo,
                    expiry,
                    row.StockQuantity,
                    row.PurchasePrice > 0 ? row.PurchasePrice : match.PurchasePrice,
                    row.SellingPrice > 0 ? row.SellingPrice : match.SellingPrice,
                    row.Company,
                    "Bulk import",
                    userId);

                if (!stockRes.Success)
                {
                    errors.Add($"Row {row.RowNumber} stock ({row.Name}): {stockRes.ErrorMessage}");
                }
                else if (match.MedicineId > 0 && updated == 0 && imported == 0)
                {
                    updated++;
                }
            }
        }

        return new MedicineImportResult(rows.Count + parseErrors.Count, imported, updated, skipped, invalid, errors);
    }

    public static (List<MedicineImportRow> Rows, List<string> Errors) ParseCsv(string csv)
    {
        var rows = new List<MedicineImportRow>();
        var errors = new List<string>();
        var lines = SplitCsvLines(csv);
        if (lines.Count == 0)
        {
            errors.Add("CSV file is empty.");
            return (rows, errors);
        }

        var headers = ParseCsvFields(lines[0])
            .Select((h, idx) => (Key: NormalizeKey(h), Index: idx))
            .Where(x => !string.IsNullOrWhiteSpace(x.Key))
            .GroupBy(x => x.Key)
            .ToDictionary(g => g.Key, g => g.First().Index);

        for (int i = 1; i < lines.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var fields = ParseCsvFields(lines[i]);
            string Get(params string[] aliases)
            {
                foreach (var a in aliases)
                {
                    if (headers.TryGetValue(a, out var idx) && idx < fields.Count)
                        return fields[idx].Trim();
                }
                return string.Empty;
            }

            if (TryBuildRow(i + 1, Get, out var row, out var error))
                rows.Add(row!);
            else
                errors.Add(error!);
        }

        return (rows, errors);
    }

    public static (List<MedicineImportRow> Rows, List<string> Errors) ParseJson(string json)
    {
        var rows = new List<MedicineImportRow>();
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(json))
        {
            errors.Add("JSON file is empty.");
            return (rows, errors);
        }

        using var doc = JsonDocument.Parse(json);
        JsonElement arr;
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
            arr = doc.RootElement;
        else if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                 (doc.RootElement.TryGetProperty("medicines", out arr) ||
                  doc.RootElement.TryGetProperty("Medicines", out arr) ||
                  doc.RootElement.TryGetProperty("items", out arr) ||
                  doc.RootElement.TryGetProperty("Items", out arr)) &&
                 arr.ValueKind == JsonValueKind.Array)
        {
            // ok
        }
        else
        {
            errors.Add("JSON root must be an array or an object containing 'medicines'.");
            return (rows, errors);
        }

        int idx = 0;
        foreach (var el in arr.EnumerateArray())
        {
            idx++;
            if (el.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"Item {idx}: Expected JSON object.");
                continue;
            }

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in el.EnumerateObject())
            {
                var val = prop.Value.ValueKind switch
                {
                    JsonValueKind.Null => string.Empty,
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    _ => prop.Value.ToString()
                };
                map[NormalizeKey(prop.Name)] = val.Trim();
            }

            string Get(params string[] aliases)
            {
                foreach (var a in aliases)
                    if (map.TryGetValue(a, out var v))
                        return v;
                return string.Empty;
            }

            if (TryBuildRow(idx, Get, out var row, out var error))
                rows.Add(row!);
            else
                errors.Add(error!);
        }

        return (rows, errors);
    }

    private static bool TryBuildRow(
        int rowNumber,
        Func<string[], string> get,
        out MedicineImportRow? row,
        out string? error)
    {
        row = null;
        error = null;

        var name = get(new[] { "name", "medicinename", "medicine", "itemname" });
        if (string.IsNullOrWhiteSpace(name))
        {
            error = $"Row {rowNumber}: Missing medicine name.";
            return false;
        }

        var sellStr = get(new[] { "sellingprice", "unitprice", "saleprice", "price", "mrp" });
        if (!TryParseDecimal(sellStr, out var sellPrice) || sellPrice < 0)
        {
            error = $"Row {rowNumber} ({name}): Invalid unit/selling price '{sellStr}'.";
            return false;
        }

        var buyStr = get(new[] { "purchaseprice", "buyprice", "costprice", "cost", "tradeprice" });
        decimal buyPrice = 0m;
        if (!string.IsNullOrWhiteSpace(buyStr) && (!TryParseDecimal(buyStr, out buyPrice) || buyPrice < 0))
        {
            error = $"Row {rowNumber} ({name}): Invalid purchase price '{buyStr}'.";
            return false;
        }

        var qtyStr = get(new[] { "stockquantity", "stock", "quantity", "qty" });
        int qty = 0;
        if (!string.IsNullOrWhiteSpace(qtyStr) && (!int.TryParse(qtyStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out qty) || qty < 0))
        {
            error = $"Row {rowNumber} ({name}): Invalid stock quantity '{qtyStr}'.";
            return false;
        }

        var minStr = get(new[] { "minstocklevel", "minstock" });
        int minStock = 10;
        if (!string.IsNullOrWhiteSpace(minStr) && (!int.TryParse(minStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out minStock) || minStock < 0))
            minStock = 10;

        DateTime? expiry = null;
        var expStr = get(new[] { "expirydate", "expiry" });
        if (!string.IsNullOrWhiteSpace(expStr) &&
            DateTime.TryParse(expStr, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedExp))
        {
            expiry = parsedExp;
        }

        row = new MedicineImportRow(
            rowNumber,
            name,
            get(new[] { "genericname", "generic", "formula" }),
            get(new[] { "category", "type" }),
            get(new[] { "unit", "uom" }),
            get(new[] { "company", "manufacturer", "brand" }),
            get(new[] { "barcode", "sku", "code" }),
            buyPrice,
            sellPrice,
            qty,
            minStock,
            get(new[] { "batchnumber", "batch", "lot" }),
            expiry);
        return true;
    }

    private static bool TryParseDecimal(string raw, out decimal value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = 0m;
            return true;
        }
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    private static string NormalizeKey(string key) =>
        new(key.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static List<string> SplitCsvLines(string csv)
    {
        var lines = new List<string>();
        using var reader = new StringReader(csv);
        string? line;
        while ((line = reader.ReadLine()) is not null)
            lines.Add(line);
        return lines;
    }

    private static List<string> ParseCsvFields(string line)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                result.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }

        result.Add(sb.ToString());
        return result;
    }
}
