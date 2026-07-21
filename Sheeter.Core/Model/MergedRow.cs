using System.Diagnostics.CodeAnalysis;

namespace Sheeter.Core.Model;

public sealed class MergedRow
{
    public required IReadOnlyDictionary<string, object?> Fields { get; init; }

    public object? this[string field] => Fields.TryGetValue(field, out var value) ? value : null;

    public MergedRow()
    {
    }

    [SetsRequiredMembers]
    public MergedRow(IReadOnlyDictionary<string, object?> fields)
    {
        Fields = fields;
    }
}
