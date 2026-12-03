using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DermaCare.Avalonia.Helpers;

public static class LicenseKeyHelper
{
    private const string SigningSecret = "DevStackX#DermaCare@2026!03180474733";

    public static string GenerateKey(
        int maxReceptionists,
        bool enablePos = true,
        bool enableInventory = true,
        bool enableAppointments = true,
        bool enableReports = true,
        bool isOfflineOnly = false,
        int durationMonths = 12)
    {
        int seats = Math.Clamp(maxReceptionists, 1, 3);
        var flags = new StringBuilder();
        flags.Append(enablePos ? 'P' : 'X');
        flags.Append(enableInventory ? 'I' : 'X');
        flags.Append(enableAppointments ? 'A' : 'X');
        flags.Append(enableReports ? 'R' : 'X');

        var mode = isOfflineOnly ? "OFF" : "ONL";
        var exp = durationMonths <= 0
            ? "LIFE"
            : DateTime.UtcNow.AddMonths(durationMonths).ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        var nonceBytes = RandomNumberGenerator.GetBytes(2);
        var nonce = Convert.ToHexString(nonceBytes);

        string payload = $"DX2-{seats}R-{flags}-{mode}-{exp}-{nonce}";
        string sig = ComputeSignature(payload);
        return $"{payload}-{sig}";
    }

    public static bool TryValidateKey(
        string? licenseKey,
        out int maxReceptionists,
        out bool enablePos,
        out bool enableInventory,
        out bool enableAppointments,
        out bool enableReports)
        => TryValidateKey(licenseKey, out maxReceptionists, out enablePos, out enableInventory, out enableAppointments, out enableReports, out _, out _);

    public static bool TryValidateKey(
        string? licenseKey,
        out int maxReceptionists,
        out bool enablePos,
        out bool enableInventory,
        out bool enableAppointments,
        out bool enableReports,
        out bool isOfflineOnly,
        out DateTime? expiresUtc)
    {
        maxReceptionists = 1;
        enablePos = false;
        enableInventory = false;
        enableAppointments = false;
        enableReports = false;
        isOfflineOnly = false;
        expiresUtc = null;

        if (string.IsNullOrWhiteSpace(licenseKey))
            return false;

        var parts = licenseKey.Trim().ToUpperInvariant().Split('-');

        // Legacy DX1 format: DX1-2R-PIAR-SIG
        if (parts.Length == 4 && parts[0] == "DX1")
        {
            if (parts[1].Length != 2 || parts[1][1] != 'R' || !int.TryParse(parts[1][..1], out int s1) || s1 < 1 || s1 > 3)
                return false;
            var f1 = parts[2];
            if (f1.Length != 4) return false;
            string p1 = $"{parts[0]}-{parts[1]}-{parts[2]}";
            if (!string.Equals(parts[3], ComputeSignature(p1), StringComparison.OrdinalIgnoreCase))
                return false;

            maxReceptionists = s1;
            enablePos = f1[0] == 'P';
            enableInventory = f1[1] == 'I';
            enableAppointments = f1[2] == 'A';
            enableReports = f1[3] == 'R';
            return true;
        }

        // DX2 format: DX2-2R-PIAR-OFF-20271204-NONCE-SIG (7 parts) or legacy 6 parts without nonce
        if ((parts.Length != 7 && parts.Length != 6) || parts[0] != "DX2")
            return false;

        if (parts[1].Length != 2 || parts[1][1] != 'R' || !int.TryParse(parts[1][..1], out int seats) || seats < 1 || seats > 3)
            return false;

        var flags = parts[2];
        if (flags.Length != 4) return false;
        if (parts[3] != "OFF" && parts[3] != "ONL") return false;

        DateTime? expDate = null;
        if (parts[4] != "LIFE")
        {
            if (!DateTime.TryParseExact(parts[4], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
                return false;
            expDate = parsed.Date.AddDays(1).AddSeconds(-1);
        }

        string payload = parts.Length == 7
            ? $"{parts[0]}-{parts[1]}-{parts[2]}-{parts[3]}-{parts[4]}-{parts[5]}"
            : $"{parts[0]}-{parts[1]}-{parts[2]}-{parts[3]}-{parts[4]}";
        string sig = parts.Length == 7 ? parts[6] : parts[5];

        if (!string.Equals(sig, ComputeSignature(payload), StringComparison.OrdinalIgnoreCase))
            return false;

        maxReceptionists = seats;
        enablePos = flags[0] == 'P';
        enableInventory = flags[1] == 'I';
        enableAppointments = flags[2] == 'A';
        enableReports = flags[3] == 'R';
        isOfflineOnly = parts[3] == "OFF";
        expiresUtc = expDate;
        return true;
    }

    private static string ComputeSignature(string payload)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(SigningSecret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash)[..12];
    }
}
