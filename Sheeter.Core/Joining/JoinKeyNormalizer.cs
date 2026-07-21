using System.Globalization;

namespace Sheeter.Core.Joining;

/// <summary>
/// Produces a canonical string form of a join key value so that, e.g., a numeric key stored as
/// 42 on one side and "42" (or 42.0) on the other side is still recognized as the same key.
/// Null keys never match anything, matching typical SQL join semantics.
/// </summary>
public static class JoinKeyNormalizer
{
    public static string? Normalize(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case string s when string.IsNullOrWhiteSpace(s):
                return null;
            case string s:
                if (double.TryParse(s.Trim(), NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
                {
                    return parsed.ToString("R", CultureInfo.InvariantCulture);
                }

                return s.Trim().ToLowerInvariant();
            case double d:
                return d.ToString("R", CultureInfo.InvariantCulture);
            case long l:
                return ((double)l).ToString("R", CultureInfo.InvariantCulture);
            case int i:
                return ((double)i).ToString("R", CultureInfo.InvariantCulture);
            case DateTime dt:
                return dt.ToString("O", CultureInfo.InvariantCulture);
            case bool b:
                return b ? "true" : "false";
            default:
                return value.ToString();
        }
    }
}
