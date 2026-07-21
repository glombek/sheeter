using System.Globalization;
using ClosedXML.Excel;
using Sheeter.Core.Model;

namespace Sheeter.Core.DataSources;

/// <summary>
/// Loads a single sheet of an .xlsx file into a <see cref="DataSource"/>. The first used row is
/// treated as the header. Column types are inferred from parsed cell values (see
/// <see cref="ColumnTypeInference"/>) rather than raw Excel cell formatting, so text-formatted
/// numeric/date columns still infer correctly.
/// </summary>
public static class ExcelDataSourceLoader
{
    public static DataSource Load(string filePath, string sheetName, string sourceName)
    {
        using var workbook = new XLWorkbook(filePath);
        var worksheet = workbook.Worksheets.Worksheet(sheetName);
        return Load(worksheet, filePath, sheetName, sourceName);
    }

    /// <summary>Lists sheet names in a workbook, for populating a sheet picker before loading.</summary>
    public static IReadOnlyList<string> GetSheetNames(string filePath)
    {
        using var workbook = new XLWorkbook(filePath);
        return workbook.Worksheets.Select(w => w.Name).ToList();
    }

    internal static DataSource Load(IXLWorksheet worksheet, string filePath, string sheetName, string sourceName)
    {
        var usedRange = worksheet.RangeUsed();
        if (usedRange is null)
        {
            return new DataSource(sourceName, filePath, sheetName, [], []);
        }

        var allRows = usedRange.RowsUsed().ToList();
        if (allRows.Count == 0)
        {
            return new DataSource(sourceName, filePath, sheetName, [], []);
        }

        var headerRow = allRows[0];
        var firstColumn = usedRange.FirstColumn().ColumnNumber();
        var lastColumn = usedRange.LastColumn().ColumnNumber();
        var columnCount = lastColumn - firstColumn + 1;

        var columnNames = new string[columnCount];
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < columnCount; i++)
        {
            var raw = headerRow.Cell(firstColumn + i).GetString().Trim();
            var name = string.IsNullOrEmpty(raw) ? $"Column{i + 1}" : raw;
            var unique = name;
            var suffix = 2;
            while (!seenNames.Add(unique))
            {
                unique = $"{name}_{suffix++}";
            }

            columnNames[i] = unique;
        }

        var dataRows = allRows.Skip(1).ToList();
        var parsedValues = new object?[dataRows.Count][];
        for (var r = 0; r < dataRows.Count; r++)
        {
            var row = dataRows[r];
            var values = new object?[columnCount];
            for (var c = 0; c < columnCount; c++)
            {
                values[c] = ParseCellValue(row.Cell(firstColumn + c));
            }

            parsedValues[r] = values;
        }

        var columns = new ColumnInfo[columnCount];
        for (var c = 0; c < columnCount; c++)
        {
            var columnValues = parsedValues.Select(row => row[c]);
            columns[c] = new ColumnInfo(columnNames[c], ColumnTypeInference.Infer(columnValues));
        }

        var rows = new List<IReadOnlyDictionary<string, object?>>(dataRows.Count);
        foreach (var values in parsedValues)
        {
            var dict = new Dictionary<string, object?>(columnCount, StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < columnCount; c++)
            {
                dict[columnNames[c]] = values[c];
            }

            rows.Add(dict);
        }

        return new DataSource(sourceName, filePath, sheetName, columns, rows);
    }

    private static object? ParseCellValue(IXLCell cell)
    {
        switch (cell.DataType)
        {
            case XLDataType.Blank:
                return null;
            case XLDataType.Boolean:
                return cell.GetBoolean();
            case XLDataType.Number:
                return cell.GetDouble();
            case XLDataType.DateTime:
                return cell.GetDateTime();
            case XLDataType.TimeSpan:
                return cell.GetTimeSpan();
            case XLDataType.Text:
            default:
                var text = cell.GetString().Trim();
                return ParseText(text);
        }
    }

    private static object? ParseText(string text)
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
