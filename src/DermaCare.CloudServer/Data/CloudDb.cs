using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace DermaCare.CloudServer.Data;

public class ClinicRecord
{
    public int ClinicId { get; set; }
    public string ClinicName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string OwnerUsername { get; set; } = string.Empty;
    public bool MustChangePassword { get; set; } = true;
    public string LicenseKey { get; set; } = string.Empty;
    public bool IsTrial { get; set; }
    public bool IsOfflineOnly { get; set; }
    public int DurationMonths { get; set; } = 12;
    public DateTime TrialEndsUtc { get; set; }
    public bool IsPaused { get; set; }
    public int MaxReceptionists { get; set; } = 1;
    public bool EnablePos { get; set; } = true;
    public bool EnableInventory { get; set; } = true;
    public bool EnableAppointments { get; set; } = true;
    public bool EnableReports { get; set; } = true;
    public DateTime? LastSyncUtc { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CloudDb
{
    private readonly string _connStr;
    private const string SigningSecret = "DevStackX#DermaCare@2026!03180474733";

    public CloudDb(IConfiguration config)
    {
        var configuredPath = config["DatabasePath"];
        var dbPath = string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(AppContext.BaseDirectory, "dermacare_cloud.db")
            : Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(AppContext.BaseDirectory, configuredPath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
        _connStr = $"Data Source={dbPath}";
        Console.WriteLine($"[CloudDb] Using SQLite database: {Path.GetFullPath(dbPath)}");
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Clinics (
                ClinicId INTEGER PRIMARY KEY AUTOINCREMENT,
                ClinicName TEXT NOT NULL,
                Address TEXT NOT NULL DEFAULT '',
                Phone TEXT NOT NULL DEFAULT '',
                Email TEXT NOT NULL DEFAULT '',
                OwnerUsername TEXT NOT NULL UNIQUE,
                PasswordHash TEXT NOT NULL,
                MustChangePassword INTEGER NOT NULL DEFAULT 1,
                LicenseKey TEXT NOT NULL,
                IsTrial INTEGER NOT NULL DEFAULT 0,
                IsOfflineOnly INTEGER NOT NULL DEFAULT 0,
                DurationMonths INTEGER NOT NULL DEFAULT 12,
                TrialEndsUtc TEXT NOT NULL,
                IsPaused INTEGER NOT NULL DEFAULT 0,
                MaxReceptionists INTEGER NOT NULL DEFAULT 1,
                EnablePos INTEGER NOT NULL DEFAULT 1,
                EnableInventory INTEGER NOT NULL DEFAULT 1,
                EnableAppointments INTEGER NOT NULL DEFAULT 1,
                EnableReports INTEGER NOT NULL DEFAULT 1,
                LastSyncUtc TEXT NULL,
                CreatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS ClinicSnapshots (
                ClinicId INTEGER PRIMARY KEY,
                PayloadJson TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Sessions (
                Token TEXT PRIMARY KEY,
                Role TEXT NOT NULL,
                ClinicId INTEGER NULL,
                Username TEXT NOT NULL,
                ExpiresAtUtc TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();

        // Safe column migration for existing cloud DBs
        foreach (var colSql in new[]
        {
            "ALTER TABLE Clinics ADD COLUMN IsOfflineOnly INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE Clinics ADD COLUMN DurationMonths INTEGER NOT NULL DEFAULT 12"
        })
        {
            try
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = colSql;
                alter.ExecuteNonQuery();
            }
            catch { /* Column already exists */ }
        }
    }

    public static string HashPassword(string password)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"DX_SALT_{password}"));
        return Convert.ToHexString(bytes);
    }

    public static string GenerateSignedLicenseKey(int seats, bool pos, bool inv, bool appt, bool rep, bool isOfflineOnly = false, int durationMonths = 12)
    {
        int clamped = Math.Clamp(seats, 1, 3);
        var flags = $"{(pos ? 'P' : 'X')}{(inv ? 'I' : 'X')}{(appt ? 'A' : 'X')}{(rep ? 'R' : 'X')}";
        var mode = isOfflineOnly ? "OFF" : "ONL";
        var exp = durationMonths <= 0
            ? "LIFE"
            : DateTime.UtcNow.AddMonths(durationMonths).ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(2));
        var payload = $"DX2-{clamped}R-{flags}-{mode}-{exp}-{nonce}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(SigningSecret));
        var sig = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)))[..12];
        return $"{payload}-{sig}";
    }

    public string CreateSession(string role, int? clinicId, string username)
    {
        var token = Guid.NewGuid().ToString("N");
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO Sessions (Token, Role, ClinicId, Username, ExpiresAtUtc) VALUES ($t, $r, $c, $u, $e)";
        cmd.Parameters.AddWithValue("$t", token);
        cmd.Parameters.AddWithValue("$r", role);
        cmd.Parameters.AddWithValue("$c", (object?)clinicId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$u", username);
        cmd.Parameters.AddWithValue("$e", DateTime.UtcNow.AddDays(7).ToString("O"));
        cmd.ExecuteNonQuery();
        return token;
    }

    public (string Role, int? ClinicId, string Username)? ValidateSession(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Role, ClinicId, Username, ExpiresAtUtc FROM Sessions WHERE Token = $t";
        cmd.Parameters.AddWithValue("$t", token);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        if (DateTime.TryParse(r.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var exp) && exp < DateTime.UtcNow) return null;
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt32(1), r.GetString(2));
    }

    public ClinicRecord CreateClinic(
        string clinicName, string address, string phone, string email,
        string ownerUsername, string tempPassword,
        int maxReceptionists, bool isTrial,
        bool pos, bool inv, bool appt, bool rep,
        bool isOfflineOnly = false, int durationMonths = 12)
    {
        var key = isTrial
            ? string.Empty
            : GenerateSignedLicenseKey(maxReceptionists, pos, inv, appt, rep, isOfflineOnly, durationMonths);
        var now = DateTime.UtcNow;
        var trialEnd = isTrial ? now.AddDays(14) : (durationMonths <= 0 ? DateTime.MaxValue : now.AddMonths(durationMonths));

        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Clinics (
                ClinicName, Address, Phone, Email, OwnerUsername, PasswordHash, MustChangePassword,
                LicenseKey, IsTrial, IsOfflineOnly, DurationMonths, TrialEndsUtc, IsPaused, MaxReceptionists,
                EnablePos, EnableInventory, EnableAppointments, EnableReports, CreatedAt
            ) VALUES (
                $cn, $ad, $ph, $em, $ou, $pw, 1,
                $lk, $tr, $off, $dur, $te, 0, $mr,
                $pos, $inv, $app, $rep, $ca
            );
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$cn", clinicName.Trim());
        cmd.Parameters.AddWithValue("$ad", address.Trim());
        cmd.Parameters.AddWithValue("$ph", phone.Trim());
        cmd.Parameters.AddWithValue("$em", email.Trim());
        cmd.Parameters.AddWithValue("$ou", ownerUsername.Trim());
        cmd.Parameters.AddWithValue("$pw", HashPassword(tempPassword));
        cmd.Parameters.AddWithValue("$lk", key);
        cmd.Parameters.AddWithValue("$tr", isTrial ? 1 : 0);
        cmd.Parameters.AddWithValue("$off", isOfflineOnly ? 1 : 0);
        cmd.Parameters.AddWithValue("$dur", durationMonths);
        cmd.Parameters.AddWithValue("$te", trialEnd.ToString("O"));
        cmd.Parameters.AddWithValue("$mr", Math.Clamp(maxReceptionists, 1, 3));
        cmd.Parameters.AddWithValue("$pos", pos ? 1 : 0);
        cmd.Parameters.AddWithValue("$inv", inv ? 1 : 0);
        cmd.Parameters.AddWithValue("$app", appt ? 1 : 0);
        cmd.Parameters.AddWithValue("$rep", rep ? 1 : 0);
        cmd.Parameters.AddWithValue("$ca", now.ToString("O"));

        var id = Convert.ToInt32(cmd.ExecuteScalar());
        return GetClinicById(id)!;
    }

    public List<ClinicRecord> GetAllClinics()
    {
        var list = new List<ClinicRecord>();
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ClinicId, ClinicName, Address, Phone, Email, OwnerUsername, MustChangePassword,
                   LicenseKey, IsTrial, IsOfflineOnly, DurationMonths, TrialEndsUtc, IsPaused, MaxReceptionists,
                   EnablePos, EnableInventory, EnableAppointments, EnableReports, LastSyncUtc, CreatedAt
            FROM Clinics ORDER BY ClinicId DESC
            """;
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(MapClinic(r));
        return list;
    }

    public ClinicRecord? GetClinicById(int id)
    {
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ClinicId, ClinicName, Address, Phone, Email, OwnerUsername, MustChangePassword,
                   LicenseKey, IsTrial, IsOfflineOnly, DurationMonths, TrialEndsUtc, IsPaused, MaxReceptionists,
                   EnablePos, EnableInventory, EnableAppointments, EnableReports, LastSyncUtc, CreatedAt
            FROM Clinics WHERE ClinicId = $id
            """;
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? MapClinic(r) : null;
    }

    public ClinicRecord? AuthenticateClinicOwner(string username, string password)
    {
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ClinicId, ClinicName, Address, Phone, Email, OwnerUsername, MustChangePassword,
                   LicenseKey, IsTrial, IsOfflineOnly, DurationMonths, TrialEndsUtc, IsPaused, MaxReceptionists,
                   EnablePos, EnableInventory, EnableAppointments, EnableReports, LastSyncUtc, CreatedAt
            FROM Clinics WHERE LOWER(OwnerUsername) = LOWER($u) AND PasswordHash = $p
            """;
        cmd.Parameters.AddWithValue("$u", username.Trim());
        cmd.Parameters.AddWithValue("$p", HashPassword(password));
        using var r = cmd.ExecuteReader();
        return r.Read() ? MapClinic(r) : null;
    }

    public bool ChangeOwnerPassword(int clinicId, string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6) return false;
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Clinics SET PasswordHash = $p, MustChangePassword = 0 WHERE ClinicId = $id";
        cmd.Parameters.AddWithValue("$p", HashPassword(newPassword));
        cmd.Parameters.AddWithValue("$id", clinicId);
        return cmd.ExecuteNonQuery() > 0;
    }

    public bool TogglePause(int clinicId)
    {
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Clinics SET IsPaused = CASE WHEN IsPaused = 1 THEN 0 ELSE 1 END WHERE ClinicId = $id";
        cmd.Parameters.AddWithValue("$id", clinicId);
        return cmd.ExecuteNonQuery() > 0;
    }

    public void UpdateLicense(int clinicId, int seats, bool isTrial, bool pos, bool inv, bool appt, bool rep, bool isOfflineOnly = false, int durationMonths = 12)
    {
        var key = isTrial ? string.Empty : GenerateSignedLicenseKey(seats, pos, inv, appt, rep, isOfflineOnly, durationMonths);
        var now = DateTime.UtcNow;
        var trialEnd = isTrial ? now.AddDays(14) : (durationMonths <= 0 ? DateTime.MaxValue : now.AddMonths(durationMonths));
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Clinics SET
                LicenseKey = $lk, IsTrial = $tr, IsOfflineOnly = $off, DurationMonths = $dur, TrialEndsUtc = $te,
                MaxReceptionists = $mr, EnablePos = $pos, EnableInventory = $inv, EnableAppointments = $app, EnableReports = $rep
            WHERE ClinicId = $id
            """;
        cmd.Parameters.AddWithValue("$lk", key);
        cmd.Parameters.AddWithValue("$tr", isTrial ? 1 : 0);
        cmd.Parameters.AddWithValue("$off", isOfflineOnly ? 1 : 0);
        cmd.Parameters.AddWithValue("$dur", durationMonths);
        cmd.Parameters.AddWithValue("$te", trialEnd.ToString("O"));
        cmd.Parameters.AddWithValue("$mr", Math.Clamp(seats, 1, 3));
        cmd.Parameters.AddWithValue("$pos", pos ? 1 : 0);
        cmd.Parameters.AddWithValue("$inv", inv ? 1 : 0);
        cmd.Parameters.AddWithValue("$app", appt ? 1 : 0);
        cmd.Parameters.AddWithValue("$rep", rep ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", clinicId);
        cmd.ExecuteNonQuery();
    }

    public DateTime SaveSnapshot(int clinicId, string payloadJson)
    {
        var nowUtc = DateTime.UtcNow;
        var nowStr = nowUtc.ToString("O");
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO ClinicSnapshots (ClinicId, PayloadJson, UpdatedAtUtc)
            VALUES ($id, $json, $dt)
            ON CONFLICT(ClinicId) DO UPDATE SET PayloadJson = $json, UpdatedAtUtc = $dt;
            UPDATE Clinics SET LastSyncUtc = $dt WHERE ClinicId = $id;
            """;
        cmd.Parameters.AddWithValue("$id", clinicId);
        cmd.Parameters.AddWithValue("$json", payloadJson);
        cmd.Parameters.AddWithValue("$dt", nowStr);
        cmd.ExecuteNonQuery();
        tx.Commit();
        return nowUtc;
    }

    public (string? PayloadJson, DateTime? UpdatedAtUtc) GetSnapshot(int clinicId)
    {
        using var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT PayloadJson, UpdatedAtUtc FROM ClinicSnapshots WHERE ClinicId = $id";
        cmd.Parameters.AddWithValue("$id", clinicId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return (null, null);
        return (r.GetString(0), DateTime.TryParse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : null);
    }

    private static ClinicRecord MapClinic(SqliteDataReader r) => new()
    {
        ClinicId = r.GetInt32(0),
        ClinicName = r.GetString(1),
        Address = r.GetString(2),
        Phone = r.GetString(3),
        Email = r.GetString(4),
        OwnerUsername = r.GetString(5),
        MustChangePassword = r.GetInt32(6) == 1,
        LicenseKey = r.GetString(7),
        IsTrial = r.GetInt32(8) == 1,
        IsOfflineOnly = r.GetInt32(9) == 1,
        DurationMonths = r.GetInt32(10),
        TrialEndsUtc = DateTime.TryParse(r.GetString(11), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var te) ? te : DateTime.UtcNow,
        IsPaused = r.GetInt32(12) == 1,
        MaxReceptionists = r.GetInt32(13),
        EnablePos = r.GetInt32(14) == 1,
        EnableInventory = r.GetInt32(15) == 1,
        EnableAppointments = r.GetInt32(16) == 1,
        EnableReports = r.GetInt32(17) == 1,
        LastSyncUtc = r.IsDBNull(18) ? null : DateTime.TryParse(r.GetString(18), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var ls) ? ls : null,
        CreatedAt = DateTime.TryParse(r.GetString(19), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var ca) ? ca : DateTime.UtcNow
    };
}
