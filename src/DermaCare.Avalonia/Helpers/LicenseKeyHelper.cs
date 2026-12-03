using System;
using System.Security.Cryptography;
using System.Text;

namespace DermaCare.Avalonia.Helpers;

public static class LicenseKeyHelper
{
    // Private signing secret for DevStackX DermaCare keys
    private const string SigningSecret = "DevStackX#DermaCare@2026!03180474733";

    public static string GenerateKey(
        int maxReceptionists,
        bool enablePos = true,
        bool enableInventory = true,
        bool enableAppointments = true,
        bool enableReports = true)
    {
        int seats = Math.Clamp(maxReceptionists, 1, 3);
        var flags = new StringBuilder();
        flags.Append(enablePos ? 'P' : 'X');
        flags.Append(enableInventory ? 'I' : 'X');
        flags.Append(enableAppointments ? 'A' : 'X');
        flags.Append(enableReports ? 'R' : 'X');

        string payload = $"DX1-{seats}R-{flags}";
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
    {
        maxReceptionists = 1;
        enablePos = false;
        enableInventory = false;
        enableAppointments = false;
        enableReports = false;

        if (string.IsNullOrWhiteSpace(licenseKey))
            return false;

        var parts = licenseKey.Trim().ToUpperInvariant().Split('-');
        if (parts.Length != 4 || parts[0] != "DX1")
            return false;

        if (parts[1].Length != 2 || parts[1][1] != 'R' || !int.TryParse(parts[1][..1], out int seats) || seats < 1 || seats > 3)
            return false;

        var flags = parts[2];
        if (flags.Length != 4)
            return false;

        string payload = $"{parts[0]}-{parts[1]}-{parts[2]}";
        string expectedSig = ComputeSignature(payload);
        if (!string.Equals(parts[3], expectedSig, StringComparison.OrdinalIgnoreCase))
            return false;

        maxReceptionists = seats;
        enablePos = flags[0] == 'P';
        enableInventory = flags[1] == 'I';
        enableAppointments = flags[2] == 'A';
        enableReports = flags[3] == 'R';
        return true;
    }

    private static string ComputeSignature(string payload)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(SigningSecret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash)[..12];
    }
}
