using System.Globalization;

namespace Sheeter.Core.Filtering;

internal static class FilterValueCoercer
{
    public static double? ToNumber(object? value)
    {
        return value switch
        {
            null => null,
            double d => d,
            long l => l,
            int i => i,
            bool b => b ? 1 : 0,
            string s when double.TryParse(s.Trim(), NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };
    }

    public static DateTime? ToDate(object? value)
    {
        return value switch
        {
            null => null,
            DateTime dt => dt,
            string s when DateTime.TryParse(s.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) => parsed,
            _ => null,
        };
    }

    public static bool? ToBoolean(object? value)
    {
        return value switch
        {
            null => null,
            bool b => b,
            string s when bool.TryParse(s.Trim(), out var parsed) => parsed,
            _ => null,
        };
    }

    public static bool IsEmpty(object? value)
    {
        return value switch
        {
            null => true,
            string s => string.IsNullOrWhiteSpace(s),
            _ => false,
        };
    }
}
