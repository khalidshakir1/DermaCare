using System;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace DermaCare.Avalonia.Helpers;

/// <summary>
/// Converts decimal/int values to clean strings and treats empty/cleared input as 0
/// so users can clear discount/payment boxes without FormatException validation errors.
/// </summary>
public sealed class SafeDecimalConverter : IValueConverter
{
    public static readonly SafeDecimalConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            decimal d => d == 0m ? string.Empty : d.ToString("0.##", CultureInfo.InvariantCulture),
            int i => i == 0 ? string.Empty : i.ToString(CultureInfo.InvariantCulture),
            _ => string.Empty
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var raw = value?.ToString()?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(raw))
            return targetType == typeof(int) ? 0 : 0m;

        // Allow trailing decimal point while typing (e.g. "10.")
        if (raw.EndsWith(".", StringComparison.Ordinal))
            return BindingOperations.DoNothing;

        if (targetType == typeof(int))
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iv)
                ? Math.Max(0, iv)
                : BindingOperations.DoNothing;

        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var dv)
            ? Math.Max(0m, dv)
            : BindingOperations.DoNothing;
    }
}
