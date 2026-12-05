using System.Text.Json;
using DermaCare.CloudServer.Data;
using DermaCare.CloudServer.Logging;
using DermaCare.CloudServer.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddProvider(new DailyFileLoggerProvider(Path.Combine(AppContext.BaseDirectory, "logs")));
builder.Services.AddSingleton<CloudDb>();
builder.Services.AddHostedService<RetentionBackgroundService>();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();
app.UseDefaultFiles();
app.UseStaticFiles();

static string? GetBearerToken(HttpRequest req)
{
    var auth = req.Headers.Authorization.ToString();
    if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        return auth["Bearer ".Length..].Trim();
    return null;
}

// ---------------- SUPER ADMIN API (DevStackX Web Console) ----------------
app.MapPost("/api/admin/login", (AdminLoginRequest req, IConfiguration cfg, CloudDb db) =>
{
    var adminUser = cfg["AdminAuth:Username"] ?? "devstackx";
    var adminPass = cfg["AdminAuth:Password"] ?? "DevStackX@0318";
    if (!string.Equals(req.Username?.Trim(), adminUser, StringComparison.OrdinalIgnoreCase) ||
        req.Password != adminPass)
        return Results.Unauthorized();

    var token = db.CreateSession("SuperAdmin", null, adminUser);
    return Results.Ok(new { token, username = adminUser });
});

app.MapGet("/api/admin/clinics", (HttpRequest req, CloudDb db) =>
{
    var session = db.ValidateSession(GetBearerToken(req));
    if (session is null || session.Value.Role != "SuperAdmin") return Results.Unauthorized();
    return Results.Ok(db.GetAllClinics());
});

app.MapPost("/api/admin/clinics", (HttpRequest req, CreateClinicRequest body, CloudDb db) =>
{
    var session = db.ValidateSession(GetBearerToken(req));
    if (session is null || session.Value.Role != "SuperAdmin") return Results.Unauthorized();
    if (string.IsNullOrWhiteSpace(body.ClinicName) || string.IsNullOrWhiteSpace(body.OwnerUsername) || string.IsNullOrWhiteSpace(body.TempPassword))
        return Results.BadRequest(new { error = "ClinicName, OwnerUsername, and TempPassword are required." });

    try
    {
        var created = db.CreateClinic(
            body.ClinicName, body.Address ?? "", body.Phone ?? "", body.Email ?? "",
            body.OwnerUsername, body.TempPassword,
            body.MaxReceptionists, body.IsTrial,
            body.EnablePos, body.EnableInventory, body.EnableAppointments, body.EnableReports,
            body.IsOfflineOnly, body.DurationMonths);
        return Results.Ok(created);
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapPost("/api/admin/clinics/{id:int}/toggle-pause", (int id, HttpRequest req, CloudDb db) =>
{
    var session = db.ValidateSession(GetBearerToken(req));
    if (session is null || session.Value.Role != "SuperAdmin") return Results.Unauthorized();
    if (!db.TogglePause(id)) return Results.NotFound();
    return Results.Ok(db.GetClinicById(id));
});

app.MapPost("/api/admin/clinics/{id:int}/update-license", (int id, HttpRequest req, UpdateLicenseRequest body, CloudDb db) =>
{
    var session = db.ValidateSession(GetBearerToken(req));
    if (session is null || session.Value.Role != "SuperAdmin") return Results.Unauthorized();
    db.UpdateLicense(id, body.MaxReceptionists, body.IsTrial, body.EnablePos, body.EnableInventory, body.EnableAppointments, body.EnableReports, body.IsOfflineOnly, body.DurationMonths);
    return Results.Ok(db.GetClinicById(id));
});

app.MapGet("/admin", () => Results.Redirect("/admin.html"));

// ---------------- CLINIC OWNER / MOBILE PWA / DESKTOP SYNC API ----------------
app.MapPost("/api/auth/login", (OwnerLoginRequest req, CloudDb db) =>
{
    var clinic = db.AuthenticateClinicOwner(req.Username ?? "", req.Password ?? "");
    if (clinic is null)
        return Results.Json(new { error = "Invalid username or password." }, statusCode: 401);

    if (clinic.IsPaused)
        return Results.Json(new { error = "Your clinic license session is PAUSED by DevStackX. Contact 0318-0474733.", isPaused = true }, statusCode: 403);

    var token = db.CreateSession("ClinicOwner", clinic.ClinicId, clinic.OwnerUsername);
    return Results.Ok(new
    {
        token,
        mustChangePassword = clinic.MustChangePassword,
        clinic
    });
});

app.MapPost("/api/auth/change-password", (HttpRequest req, ChangePasswordRequest body, CloudDb db) =>
{
    var session = db.ValidateSession(GetBearerToken(req));
    if (session is null || session.Value.ClinicId is null) return Results.Unauthorized();
    if (!db.ChangeOwnerPassword(session.Value.ClinicId.Value, body.NewPassword ?? ""))
        return Results.BadRequest(new { error = "Password must be at least 6 characters." });

    return Results.Ok(new { message = "Password updated successfully.", mustChangePassword = false });
});

app.MapPost("/api/license/check", (HttpRequest req, CloudDb db) =>
{
    var session = db.ValidateSession(GetBearerToken(req));
    if (session is null || session.Value.ClinicId is null) return Results.Unauthorized();
    var clinic = db.GetClinicById(session.Value.ClinicId.Value);
    if (clinic is null) return Results.NotFound();
    return Results.Ok(new
    {
        clinic.IsPaused,
        clinic.IsTrial,
        clinic.TrialEndsUtc,
        clinic.LicenseKey,
        clinic.MaxReceptionists,
        clinic.EnablePos,
        clinic.EnableInventory,
        clinic.EnableAppointments,
        clinic.EnableReports
    });
});

app.MapPost("/api/sync/reports", async (HttpRequest req, CloudDb db) =>
{
    var token = GetBearerToken(req);
    var session = db.ValidateSession(token);
    if (session is null || session.Value.ClinicId is null)
    {
        app.Logger.LogWarning("[Sync] Rejected 401: missing/expired session token.");
        return Results.Json(new { error = "Invalid or expired cloud session. Please reconnect." }, statusCode: 401);
    }

    var clinic = db.GetClinicById(session.Value.ClinicId.Value);
    if (clinic is null || clinic.IsPaused)
    {
        app.Logger.LogWarning("[Sync] Rejected 403: clinic {ClinicId} missing or paused.", session.Value.ClinicId);
        return Results.Json(new { error = "License is paused." }, statusCode: 403);
    }

    using var reader = new StreamReader(req.Body);
    var json = await reader.ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(json))
        return Results.BadRequest(new { error = "Empty sync payload." });

    try
    {
        using var _ = JsonDocument.Parse(json);
    }
    catch (JsonException ex)
    {
        app.Logger.LogWarning(ex, "[Sync] Rejected 400 for clinic {ClinicId}: invalid JSON", clinic.ClinicId);
        return Results.BadRequest(new { error = "Invalid JSON payload." });
    }

    var syncedAtUtc = db.SaveSnapshot(clinic.ClinicId, json);
    app.Logger.LogInformation("[Sync] Saved snapshot for clinic {ClinicId} ({ClinicName}), {Bytes} bytes at {SyncedAtUtc:O}",
        clinic.ClinicId, clinic.ClinicName, json.Length, syncedAtUtc);
    return Results.Ok(new { syncedAtUtc, clinicId = clinic.ClinicId });
});

app.MapGet("/api/reports/summary", (HttpRequest req, CloudDb db) =>
{
    var session = db.ValidateSession(GetBearerToken(req));
    if (session is null || session.Value.ClinicId is null) return Results.Unauthorized();
    var clinic = db.GetClinicById(session.Value.ClinicId.Value);
    if (clinic is null) return Results.NotFound();
    if (clinic.IsPaused)
        return Results.Json(new { error = "Your clinic session is PAUSED by DevStackX (0318-0474733).", isPaused = true }, statusCode: 403);

    var (payloadJson, updatedAt) = db.GetSnapshot(clinic.ClinicId);
    JsonElement? snapshot = null;
    if (!string.IsNullOrWhiteSpace(payloadJson))
    {
        using var doc = JsonDocument.Parse(payloadJson);
        snapshot = doc.RootElement.Clone();
    }

    return Results.Ok(new
    {
        clinic,
        updatedAtUtc = updatedAt,
        snapshot
    });
});

app.Run();

public record AdminLoginRequest(string? Username, string? Password);
public record OwnerLoginRequest(string? Username, string? Password);
public record ChangePasswordRequest(string? NewPassword);
public record CreateClinicRequest(
    string ClinicName, string? Address, string? Phone, string? Email,
    string OwnerUsername, string TempPassword,
    int MaxReceptionists = 1, bool IsTrial = false,
    bool EnablePos = true, bool EnableInventory = true, bool EnableAppointments = true, bool EnableReports = true,
    bool IsOfflineOnly = false, int DurationMonths = 12);
public record UpdateLicenseRequest(
    int MaxReceptionists, bool IsTrial,
    bool EnablePos, bool EnableInventory, bool EnableAppointments, bool EnableReports,
    bool IsOfflineOnly = false, int DurationMonths = 12);
