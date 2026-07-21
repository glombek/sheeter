namespace Sheeter.Core.Filtering;

/// <summary>
/// A nestable group of conditions and subgroups combined with a single AND/OR combinator.
/// An empty group (no conditions, no subgroups) evaluates to true under And and false under Or.
/// </summary>
public sealed class FilterGroup
{
    public LogicalOperator Combinator { get; init; } = LogicalOperator.And;
    public IReadOnlyList<FilterCondition> Conditions { get; init; } = [];
    public IReadOnlyList<FilterGroup> Groups { get; init; } = [];
}
