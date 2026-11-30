using System;
using System.IO;
using System.Linq;
using System.Reflection;
using PdfSharp.Fonts;

namespace DermaCare.Avalonia.Helpers;

public sealed class CrossPlatformFontResolver : IFontResolver
{
    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
    {
        return new FontResolverInfo(isBold ? "derma-bold" : "derma-regular");
    }

    public byte[]? GetFont(string faceName)
    {
        var isBold = faceName.EndsWith("bold", StringComparison.OrdinalIgnoreCase);

        var candidates = isBold
            ? new[]
            {
                "/System/Library/Fonts/Supplemental/Arial Bold.ttf",
                "/Library/Fonts/Arial Bold.ttf",
                @"C:\Windows\Fonts\arialbd.ttf",
                @"C:\Windows\Fonts\segoeuib.ttf",
                "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
            }
            : new[]
            {
                "/System/Library/Fonts/Supplemental/Arial.ttf",
                "/Library/Fonts/Arial.ttf",
                @"C:\Windows\Fonts\arial.ttf",
                @"C:\Windows\Fonts\segoeui.ttf",
                "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
            };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return File.ReadAllBytes(path);
        }

        // Fallback: load embedded Inter font from Avalonia.Fonts.Inter
        var interAsm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "Avalonia.Fonts.Inter")
            ?? Assembly.Load("Avalonia.Fonts.Inter");

        var resourceNames = interAsm.GetManifestResourceNames();
        var target = isBold
            ? resourceNames.FirstOrDefault(n => n.Contains("Bold", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase))
            : resourceNames.FirstOrDefault(n => n.Contains("Regular", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase));

        target ??= resourceNames.FirstOrDefault(n => n.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase));
        if (target is not null)
        {
            using var stream = interAsm.GetManifestResourceStream(target);
            if (stream is not null)
            {
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                return ms.ToArray();
            }
        }

        return null;
    }
}
