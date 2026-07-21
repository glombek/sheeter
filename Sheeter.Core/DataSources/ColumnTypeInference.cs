using Sheeter.Core.Model;

namespace Sheeter.Core.DataSources;

/// <summary>
/// Infers a column's logical type from the parsed cell values observed in it. Text-formatted
/// cells are parsed eagerly (see <see cref="ExcelDataSourceLoader"/>), so a column that is
/// stored as text in Excel but whose values all look like numbers/dates still infers correctly.
/// </summary>
public static class ColumnTypeInference
{
    public static ColumnType Infer(IEnumerable<object?> values)
    {
        var nonNull = values.Where(v => v is not null).ToList();
        if (nonNull.Count == 0)
        {
            return ColumnType.String;
        }

        if (nonNull.All(v => v is bool))
        {
            return ColumnType.Boolean;
        }

        if (nonNull.All(v => v is double or long or int))
        {
            return ColumnType.Number;
        }

        if (nonNull.All(v => v is DateTime))
        {
            return ColumnType.Date;
        }

        return ColumnType.String;
    }
}
