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

    public static async Task<CloudLoginResult> LoginAsync(string serverUrl, string username, string password)
    {
        try
        {
            var baseUrl = serverUrl.TrimEnd('/');
            var body = JsonSerializer.Serialize(new { username, password });
            using var resp = await Http.PostAsync($"{baseUrl}/api/auth/login",
                new StringContent(body, Encoding.UTF8, "application/json"));

            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!resp.IsSuccessStatusCode)
            {
                return new CloudLoginResult
                {
                    Success = false,
                    IsPaused = root.TryGetProperty("isPaused", out var p) && p.GetBoolean(),
                    ErrorMessage = root.TryGetProperty("error", out var e) ? e.GetString() : "Cloud login failed."
                };
            }

            var token = root.GetProperty("token").GetString() ?? string.Empty;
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
            var baseUrl = serverUrl.TrimEnd('/');
            var payload = new
            {
                totalBilled = summary.TotalBilled,
                totalCollected = summary.TotalCollected,
                totalAppointments = summary.TotalAppointments,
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
                    cost = s.PurchaseCost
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
            if ((int)resp.StatusCode == 403)
                return new ServiceResult<bool>(false, ErrorMessage: "Clinic session is PAUSED by DevStackX (0318-0474733).");
            return resp.IsSuccessStatusCode
                ? new ServiceResult<bool>(true, true)
                : new ServiceResult<bool>(false, ErrorMessage: $"Sync failed ({(int)resp.StatusCode}).");
        }
        catch (Exception ex)
        {
            return new ServiceResult<bool>(false, ErrorMessage: $"Cloud sync error: {ex.Message}");
        }
    }
}
