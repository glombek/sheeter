using System.Globalization;

namespace Sheeter.Core.Model;

/// <summary>
/// Recognises a typed value (bool/number/date) inside a piece of text, falling back to the text
/// itself. Shared by spreadsheet loading — where a numeric or date column can be stored as text —
/// and by spreadsheet export, where a Scriban calculated column always renders to a string but
/// should still land in the sheet as a real number or date where it plainly is one.
/// </summary>
public static class TextValueParser
{
    public static object? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (bool.TryParse(text, out var b))
        {
            return b;
        }

        if (double.TryParse(text, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d))
        {
            return d;
        }

        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            return dt;
        }

        return text;
    }
}
