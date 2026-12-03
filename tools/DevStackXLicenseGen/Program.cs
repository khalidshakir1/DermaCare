using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

Console.WriteLine("=== DevStackX DermaCare License Key Generator ===");
if (args.Length == 0)
{
    Console.WriteLine("Sample Keys:");
    Console.WriteLine($"  Offline Desktop Only (1 Rec, 1 Year):  {Generate(1, true, true, true, true, true, 12)}");
    Console.WriteLine($"  Offline Desktop Only (2 Rec, Lifetime): {Generate(2, true, true, true, true, true, 0)}");
    Console.WriteLine($"  Online + Mobile App  (2 Rec, 1 Year):  {Generate(2, true, true, true, true, false, 12)}");
    Console.WriteLine($"  Online + Mobile App  (3 Rec, 6 Mos):   {Generate(3, true, true, true, true, false, 6)}");
    Console.WriteLine();
    Console.WriteLine("Custom Usage: dotnet run -- <seats:1|2|3> <pos:1|0> <inv:1|0> <appt:1|0> <reports:1|0> <mode:offline|online> <months:1|3|6|12|0>");
    return;
}

int seats = Math.Clamp(int.Parse(args[0]), 1, 3);
bool pos = args.Length < 2 || args[1] == "1";
bool inv = args.Length < 3 || args[2] == "1";
bool app = args.Length < 4 || args[3] == "1";
bool rep = args.Length < 5 || args[4] == "1";
bool offline = args.Length >= 6 && args[5].Equals("offline", StringComparison.OrdinalIgnoreCase);
int months = args.Length >= 7 ? int.Parse(args[6]) : 12;
Console.WriteLine($"Generated Key: {Generate(seats, pos, inv, app, rep, offline, months)}");

static string Generate(int seats, bool pos, bool inv, bool app, bool rep, bool offline, int months)
{
    var flags = $"{(pos ? 'P' : 'X')}{(inv ? 'I' : 'X')}{(app ? 'A' : 'X')}{(rep ? 'R' : 'X')}";
    var mode = offline ? "OFF" : "ONL";
    var exp = months <= 0 ? "LIFE" : DateTime.UtcNow.AddMonths(months).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(2));
    var payload = $"DX2-{seats}R-{flags}-{mode}-{exp}-{nonce}";
    using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("DevStackX#DermaCare@2026!03180474733"));
    var sig = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)))[..12];
    return $"{payload}-{sig}";
}
