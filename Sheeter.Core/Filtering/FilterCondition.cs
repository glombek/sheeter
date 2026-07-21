namespace Sheeter.Core.Filtering;

/// <summary>
/// A single predicate against one merged column. <see cref="Value"/> is the raw text entered by
/// the user (e.g. from a date picker or text box) and is coerced against the column's inferred
/// type at evaluation time; it is unused for <see cref="FilterOperator.Empty"/> and
/// <see cref="FilterOperator.NotEmpty"/>.
/// </summary>
public sealed class FilterCondition
{
    public required string Field { get; init; }
    public required FilterOperator Operator { get; init; }
    public string? Value { get; init; }
}
