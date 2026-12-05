using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.Helpers;

public class CloudLoginResult
{
    public bool Success { get; set; }
    public string Token { get; set; } = string.Empty;
    public bool MustChangePassword { get; set; }
    public bool IsPaused { get; set; }
    public string? ErrorMessage { get; set; }
    public string? LicenseKey { get; set; }
    public int MaxReceptionists { get; set; } = 3;
    public string ClinicName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
}

public static class CloudSyncClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static string? ActiveToken { get; set; }
    public static string ActiveServerUrl { get; set; } = "https://derma.devstackx.com";
    public static DateTime? LastSyncedAtUtc { get; private set; }

    public static event Action<string>? DataChanged;

    public static void NotifyDataChanged(string source = "update")
    {
        DataChanged?.Invoke(source);
    }

    public static void RestoreFromStore(PharmacyPosStore posStore)
    {
        var cfg = posStore.GetCloudConfig();
        if (!string.IsNullOrWhiteSpace(cfg.ServerUrl))
            ActiveServerUrl = cfg.ServerUrl.Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(ActiveToken) && !string.IsNullOrWhiteSpace(cfg.ActiveToken))
            ActiveToken = cfg.ActiveToken;
        if (cfg.LastSyncUtc.HasValue)
            LastSyncedAtUtc = cfg.LastSyncUtc;
    }

    public static void SaveSessionToStore(PharmacyPosStore posStore, string serverUrl, string username, string password, string token, DateTime? lastSyncUtc = null)
    {
        var existing = posStore.GetCloudConfig();
        existing.ServerUrl = string.IsNullOrWhiteSpace(serverUrl) ? ActiveServerUrl : serverUrl.Trim().TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(username)) existing.Username = username.Trim();
        if (!string.IsNullOrWhiteSpace(password)) existing.Password = password;
        existing.ActiveToken = token?.Trim() ?? string.Empty;
        if (lastSyncUtc.HasValue) existing.LastSyncUtc = lastSyncUtc;
        posStore.SaveCloudConfig(existing);
    }

    public static async Task<CloudLoginResult> LoginAsync(string serverUrl, string username, string password)
    {
        try
        {
            var baseUrl = serverUrl?.Trim().TrimEnd('/') ?? string.Empty;
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return new CloudLoginResult { Success = false, ErrorMessage = "Invalid Cloud Server URL." };
            }

            var body = JsonSerializer.Serialize(new { username, password });
            using var resp = await Http.PostAsync($"{baseUrl}/api/auth/login",
                new StringContent(body, Encoding.UTF8, "application/json"));

            var json = await resp.Content.ReadAsStringAsync();
            JsonDocument? doc = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(json))
                    doc = JsonDocument.Parse(json);
            }
            catch (JsonException)
            {
                return new CloudLoginResult
                {
                    Success = false,
                    ErrorMessage = $"Unexpected server response ({(int)resp.StatusCode}) from {baseUrl}."
                };
            }

            using (doc)
            {
                var root = doc?.RootElement ?? default;

                if (!resp.IsSuccessStatusCode)
                {
                    return new CloudLoginResult
                    {
                        Success = false,
                        IsPaused = doc is not null && root.TryGetProperty("isPaused", out var p) && p.GetBoolean(),
                        ErrorMessage = doc is not null && root.TryGetProperty("error", out var e)
                            ? e.GetString()
                            : $"Cloud login failed ({(int)resp.StatusCode})."
                    };
                }

                var token = doc is not null && root.TryGetProperty("token", out var tk) ? tk.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(token))
                    return new CloudLoginResult { Success = false, ErrorMessage = "Cloud login succeeded but returned no session token." };

                ActiveToken = token;
                ActiveServerUrl = baseUrl;

                var mustChange = root.TryGetProperty("mustChangePassword", out var mcp) && mcp.GetBoolean();
                string? key = null;
                int seats = 3;
                string cName = string.Empty, cAddr = string.Empty, cPhone = string.Empty, cEmail = string.Empty;
                if (root.TryGetProperty("clinic", out var clinic))
                {
                    key = clinic.TryGetProperty("licenseKey", out var lk) ? lk.GetString() : null;
                    seats = clinic.TryGetProperty("maxReceptionists", out var mr) ? mr.GetInt32() : 3;
                    cName = clinic.TryGetProperty("clinicName", out var cn) ? cn.GetString() ?? "" : "";
                    cAddr = clinic.TryGetProperty("address", out var ca) ? ca.GetString() ?? "" : "";
                    cPhone = clinic.TryGetProperty("phone", out var cp) ? cp.GetString() ?? "" : "";
                    cEmail = clinic.TryGetProperty("email", out var ce) ? ce.GetString() ?? "" : "";
                }

                return new CloudLoginResult
                {
                    Success = true,
                    Token = token,
                    MustChangePassword = mustChange,
                    LicenseKey = key,
                    MaxReceptionists = seats,
                    ClinicName = cName,
                    Address = cAddr,
                    Phone = cPhone,
                    Email = cEmail
                };
            }
        }
        catch (Exception ex)
        {
            return new CloudLoginResult { Success = false, ErrorMessage = $"Cloud unreachable: {ex.Message}" };
        }
    }

    public static async Task<ServiceResult<bool>> ChangePasswordAsync(string serverUrl, string token, string newPassword)
    {
        try
        {
            var baseUrl = serverUrl.TrimEnd('/');
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/auth/change-password");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Content = new StringContent(JsonSerializer.Serialize(new { newPassword }), Encoding.UTF8, "application/json");
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
                return new ServiceResult<bool>(false, ErrorMessage: "Password must be at least 6 characters.");
            return new ServiceResult<bool>(true, true);
        }
        catch (Exception ex)
        {
            return new ServiceResult<bool>(false, ErrorMessage: ex.Message);
        }
    }

    public static async Task<ServiceResult<bool>> SyncReportsAsync(
        string serverUrl,
        string token,
        ClinicReportSummary summary,
        IReadOnlyList<Medicine> medicines,
        IReadOnlyList<MedicineBatch> expiring,
        IReadOnlyList<SupplierReportSummary> suppliers,
        IReadOnlyList<AuditLog> logs)
    {
        try
        {
            var baseUrl = serverUrl?.Trim().TrimEnd('/') ?? string.Empty;
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return new ServiceResult<bool>(false, ErrorMessage: "Invalid Cloud Server URL.");
            }

            if (string.IsNullOrWhiteSpace(token))
                return new ServiceResult<bool>(false, ErrorMessage: "Not connected to Cloud. Connect in Settings -> License & Trial first.");

            var payload = new
            {
                totalBilled = summary.TotalBilled,
                totalCollected = summary.TotalCollected,
                totalDiscount = summary.TotalDiscount,
                totalAppointments = summary.TotalAppointments,
                completedAppointments = summary.CompletedAppointments,
                newPatients = summary.NewPatients,
                revenueByMethod = summary.RevenueByMethod.Select(r => new
                {
                    method = r.Method.ToString(),
                    count = r.Count,
                    amount = r.Amount
                }),
                invoices = summary.Invoices.Select(i => new
                {
                    billNumber = i.BillNumber,
                    customer = i.DisplayCustomerName,
                    total = i.TotalAmount,
                    paid = i.PaidAmount,
                    status = i.Status.ToString()
                }),
                stockItems = medicines.Select(m => new
                {
                    name = m.Name,
                    category = m.Category,
                    stock = m.CurrentStock,
                    buy = m.PurchasePrice,
                    sell = m.SellingPrice
                }),
                expiringBatches = expiring.Select(b => new
                {
                    medicine = b.Medicine?.Name ?? "",
                    batch = b.BatchNumber,
                    expiry = b.ExpiryDate.ToString("dd/MM/yyyy"),
                    qty = b.QuantityRemaining
                }),
                suppliers = suppliers.Select(s => new
                {
                    name = s.SupplierName,
                    batches = s.BatchCount,
                    units = s.UnitsPurchased,
                    cost = s.PurchaseCost,
                    unitsReturned = s.UnitsReturned,
                    returnCost = s.ReturnCost
                }),
                appointments = summary.Appointments.Select(a => new
                {
                    token = a.TokenNumber,
                    patient = a.DisplayPatientName,
                    type = a.Type.ToString(),
                    status = a.Status.ToString()
                }),
                auditLogs = logs.Take(50).Select(l => new
                {
                    time = l.Timestamp.ToString("dd/MM/yyyy HH:mm"),
                    action = l.Action,
                    table = l.TableName,
                    record = l.RecordId
                })
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/sync/reports");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await Http.SendAsync(req);
            var respBody = await resp.Content.ReadAsStringAsync();

            if ((int)resp.StatusCode == 403)
                return new ServiceResult<bool>(false, ErrorMessage: "Clinic session is PAUSED by DevStackX (0318-0474733).");

            if ((int)resp.StatusCode == 401)
                return new ServiceResult<bool>(false, ErrorMessage: "Cloud session expired or invalid (401). Please reconnect in Settings -> License & Trial.");

            if (!resp.IsSuccessStatusCode)
            {
                var detail = ExtractErrorDetail(respBody);
                return new ServiceResult<bool>(false, ErrorMessage: string.IsNullOrWhiteSpace(detail)
                    ? $"Sync failed ({(int)resp.StatusCode})."
                    : $"Sync failed ({(int)resp.StatusCode}): {detail}");
            }

            // Confirm the server actually persisted the snapshot (avoid false-positive 200 HTML/proxy responses)
            try
            {
                using var doc = JsonDocument.Parse(respBody);
                if (!doc.RootElement.TryGetProperty("syncedAtUtc", out var syncedProp))
                    return new ServiceResult<bool>(false, ErrorMessage: "Cloud server did not confirm snapshot persistence (missing syncedAtUtc).");

                LastSyncedAtUtc = syncedProp.TryGetDateTime(out var dt) ? dt.ToUniversalTime() : DateTime.UtcNow;
                return new ServiceResult<bool>(true, true);
            }
            catch (JsonException)
            {
                return new ServiceResult<bool>(false, ErrorMessage: $"Cloud server returned invalid JSON ({(int)resp.StatusCode}). Check Cloud Server URL.");
            }
        }
        catch (Exception ex)
        {
            return new ServiceResult<bool>(false, ErrorMessage: $"Cloud sync error: {ex.Message}");
        }
    }

    public static async Task<ServiceResult<bool>> SyncReportsWithAutoReconnectAsync(
        PharmacyPosStore posStore,
        ClinicReportSummary summary,
        IReadOnlyList<Medicine> medicines,
        IReadOnlyList<MedicineBatch> expiring,
        IReadOnlyList<SupplierReportSummary> suppliers,
        IReadOnlyList<AuditLog> logs)
    {
        RestoreFromStore(posStore);
        var cfg = posStore.GetCloudConfig();

        if (string.IsNullOrWhiteSpace(ActiveToken) &&
            !string.IsNullOrWhiteSpace(cfg.Username) &&
            !string.IsNullOrWhiteSpace(cfg.Password))
        {
            var login = await LoginAsync(ActiveServerUrl, cfg.Username, cfg.Password);
            if (!login.Success)
                return new ServiceResult<bool>(false, ErrorMessage: login.ErrorMessage ?? "Cloud login failed.");

            SaveSessionToStore(posStore, ActiveServerUrl, cfg.Username, cfg.Password, login.Token);
        }

        if (string.IsNullOrWhiteSpace(ActiveToken))
            return new ServiceResult<bool>(false, ErrorMessage: "Connect to Cloud in Settings -> License & Trial first.");

        var res = await SyncReportsAsync(ActiveServerUrl, ActiveToken, summary, medicines, expiring, suppliers, logs);
        if (!res.Success &&
            res.ErrorMessage?.Contains("(401)", StringComparison.OrdinalIgnoreCase) == true &&
            !string.IsNullOrWhiteSpace(cfg.Username) &&
            !string.IsNullOrWhiteSpace(cfg.Password))
        {
            // Token expired or server DB reset: re-authenticate once and retry
            ActiveToken = null;
            var login = await LoginAsync(ActiveServerUrl, cfg.Username, cfg.Password);
            if (login.Success)
            {
                SaveSessionToStore(posStore, ActiveServerUrl, cfg.Username, cfg.Password, login.Token);
                res = await SyncReportsAsync(ActiveServerUrl, ActiveToken!, summary, medicines, expiring, suppliers, logs);
            }
        }

        if (res.Success)
        {
            cfg = posStore.GetCloudConfig();
            cfg.ServerUrl = ActiveServerUrl;
            cfg.ActiveToken = ActiveToken ?? string.Empty;
            cfg.LastSyncUtc = LastSyncedAtUtc ?? DateTime.UtcNow;
            posStore.SaveCloudConfig(cfg);
        }

        return res;
    }

    public static async Task<ServiceResult<bool>> SyncRecentFromServicesAsync(
        PharmacyPosStore posStore,
        IReportService reportService,
        IInventoryService inventoryService,
        IAdminService adminService)
    {
        var from = DateTime.Today.AddDays(-30);
        var to = DateTime.Today;
        var summary = await reportService.GenerateSummaryAsync(from, to);
        var suppliers = await reportService.GetSupplierReportAsync(from, to, null);
        var meds = await inventoryService.GetMedicinesAsync();
        var alertDays = posStore.GetSettings().ExpiryAlertDaysAhead;
        var expiring = await inventoryService.GetExpiringBatchesAsync(alertDays);
        var logs = await adminService.GetRecentAuditLogsAsync(50);

        return await SyncReportsWithAutoReconnectAsync(posStore, summary, meds, expiring, suppliers, logs);
    }

    private static string? ExtractErrorDetail(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err))
                return err.GetString();
        }
        catch { /* non-JSON body */ }
        return null;
    }
}
