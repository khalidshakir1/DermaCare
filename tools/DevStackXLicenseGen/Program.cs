using System;
using System.Security.Cryptography;
using System.Text;

Console.WriteLine("=== DevStackX DermaCare License Key Generator ===");
if (args.Length == 0)
{
    Console.WriteLine("Sample Full-Suite Keys:");
    Console.WriteLine($"  1 Receptionist (All Modules): {Generate(1, true, true, true, true)}");
    Console.WriteLine($"  2 Receptionists (All Modules): {Generate(2, true, true, true, true)}");
    Console.WriteLine($"  3 Receptionists (All Modules): {Generate(3, true, true, true, true)}");
    Console.WriteLine($"  1 Receptionist (POS + Appt Only): {Generate(1, true, false, true, false)}");
    Console.WriteLine();
    Console.WriteLine("Custom Usage: dotnet run -- <seats:1|2|3> <pos:1|0> <inv:1|0> <appt:1|0> <reports:1|0>");
    return;
}

int seats = Math.Clamp(int.Parse(args[0]), 1, 3);
bool pos = args.Length < 2 || args[1] == "1";
bool inv = args.Length < 3 || args[2] == "1";
bool app = args.Length < 4 || args[3] == "1";
bool rep = args.Length < 5 || args[4] == "1";
Console.WriteLine($"Generated Key: {Generate(seats, pos, inv, app, rep)}");

static string Generate(int seats, bool pos, bool inv, bool app, bool rep)
{
    var flags = $"{(pos ? 'P' : 'X')}{(inv ? 'I' : 'X')}{(app ? 'A' : 'X')}{(rep ? 'R' : 'X')}";
    var payload = $"DX1-{seats}R-{flags}";
    using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("DevStackX#DermaCare@2026!03180474733"));
    var sig = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)))[..12];
    return $"{payload}-{sig}";
}
