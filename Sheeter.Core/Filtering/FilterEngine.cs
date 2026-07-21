using Sheeter.Core.Model;

namespace Sheeter.Core.Filtering;

/// <summary>
/// Filters a <see cref="MergeResult"/> against a <see cref="FilterGroup"/>. Gt/lt/date operators
/// are driven by each field's inferred <see cref="ColumnType"/> rather than guessing per-filter,
/// so a Number/Date column always compares numerically/temporally even if an individual cell's
/// raw value happens to be a string.
/// </summary>
public static class FilterEngine
{
    public static MergeResult Apply(MergeResult input, FilterGroup filter)
    {
        var columnTypes = input.Columns.ToDictionary(c => c.Name, c => c.Type, StringComparer.OrdinalIgnoreCase);
        var filteredRows = input.Rows.Where(row => Evaluate(filter, row, columnTypes)).ToList();
        return new MergeResult(input.Columns, filteredRows);
    }

    private static bool Evaluate(FilterGroup group, MergedRow row, IReadOnlyDictionary<string, ColumnType> columnTypes)
    {
        var results = group.Conditions.Select(c => EvaluateCondition(c, row, columnTypes))
            .Concat(group.Groups.Select(g => Evaluate(g, row, columnTypes)));

        return group.Combinator == LogicalOperator.And ? results.All(r => r) : results.Any(r => r);
    }

    private static bool EvaluateCondition(FilterCondition condition, MergedRow row, IReadOnlyDictionary<string, ColumnType> columnTypes)
    {
        if (!columnTypes.TryGetValue(condition.Field, out var columnType))
        {
            throw new FilterException($"Field '{condition.Field}' does not exist in the merged column schema.");
        }

        var actual = row[condition.Field];

        switch (condition.Operator)
        {
            case FilterOperator.Empty:
                return FilterValueCoercer.IsEmpty(actual);
            case FilterOperator.NotEmpty:
                return !FilterValueCoercer.IsEmpty(actual);
            case FilterOperator.Equals:
                return CompareEquals(actual, condition.Value, columnType);
            case FilterOperator.NotEquals:
                return !CompareEquals(actual, condition.Value, columnType);
            case FilterOperator.Contains:
                return actual is not null && condition.Value is not null &&
                       actual.ToString()!.Contains(condition.Value, StringComparison.OrdinalIgnoreCase);
            case FilterOperator.GreaterThan:
                return CompareOrder(actual, condition.Value, columnType, condition.Field) is { } gt && gt > 0;
            case FilterOperator.LessThan:
                return CompareOrder(actual, condition.Value, columnType, condition.Field) is { } lt && lt < 0;
            case FilterOperator.DateBefore:
                return CompareDates(actual, condition.Value, columnType, condition.Field) is { } before && before < 0;
            case FilterOperator.DateAfter:
                return CompareDates(actual, condition.Value, columnType, condition.Field) is { } after && after > 0;
            case FilterOperator.DateEquals:
                return CompareDates(actual, condition.Value, columnType, condition.Field) == 0;
            default:
                throw new NotSupportedException($"Unsupported filter operator '{condition.Operator}'.");
        }
    }

    private static bool CompareEquals(object? actual, string? raw, ColumnType columnType)
    {
        switch (columnType)
        {
            case ColumnType.Number:
                var actualNumber = FilterValueCoercer.ToNumber(actual);
                var rawNumber = FilterValueCoercer.ToNumber(raw);
                return actualNumber.HasValue && rawNumber.HasValue && actualNumber.Value == rawNumber.Value;
            case ColumnType.Date:
                var actualDate = FilterValueCoercer.ToDate(actual);
                var rawDate = FilterValueCoercer.ToDate(raw);
                return actualDate.HasValue && rawDate.HasValue && actualDate.Value == rawDate.Value;
            case ColumnType.Boolean:
                var actualBool = FilterValueCoercer.ToBoolean(actual);
                var rawBool = FilterValueCoercer.ToBoolean(raw);
                return actualBool.HasValue && rawBool.HasValue && actualBool.Value == rawBool.Value;
            default:
                var actualText = actual?.ToString()?.Trim() ?? string.Empty;
                var rawText = raw?.Trim() ?? string.Empty;
                return string.Equals(actualText, rawText, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Returns null when the row's own value is empty/unparseable (such a row never matches
    /// GreaterThan/LessThan). Throws only when the filter's configured comparison value itself
    /// can't be parsed against the column's type, since that indicates a misconfigured filter.
    /// </summary>
    private static int? CompareOrder(object? actual, string? raw, ColumnType columnType, string field)
    {
        switch (columnType)
        {
            case ColumnType.Number:
                var rawNumber = FilterValueCoercer.ToNumber(raw);
                if (!rawNumber.HasValue)
                {
                    throw new FilterException($"Cannot numerically compare field '{field}': filter value could not be parsed as a number.");
                }

                var actualNumber = FilterValueCoercer.ToNumber(actual);
                return actualNumber?.CompareTo(rawNumber.Value);
            case ColumnType.Date:
                var rawDate = FilterValueCoercer.ToDate(raw);
                if (!rawDate.HasValue)
                {
                    throw new FilterException($"Cannot compare field '{field}': filter value could not be parsed as a date.");
                }

                var actualDate = FilterValueCoercer.ToDate(actual);
                return actualDate?.CompareTo(rawDate.Value);
            case ColumnType.String:
                if (actual is null)
                {
                    return null;
                }

                var rawText = raw ?? string.Empty;
                return string.CompareOrdinal(actual.ToString(), rawText);
            default:
                throw new FilterException($"GreaterThan/LessThan is not supported on Boolean field '{field}'.");
        }
    }

    private static int? CompareDates(object? actual, string? raw, ColumnType columnType, string field)
    {
        if (columnType != ColumnType.Date)
        {
            throw new FilterException($"DateBefore/DateAfter/DateEquals requires field '{field}' to be inferred as a Date column.");
        }

        var actualDate = FilterValueCoercer.ToDate(actual);
        var rawDate = FilterValueCoercer.ToDate(raw);
        if (!actualDate.HasValue || !rawDate.HasValue)
        {
            return null;
        }

        return actualDate.Value.Date.CompareTo(rawDate.Value.Date);
    }
}
