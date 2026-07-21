using System.Diagnostics.CodeAnalysis;

namespace Sheeter.Core.Model;

public sealed class MergeResult
{
    public required IReadOnlyList<ColumnInfo> Columns { get; init; }
    public required IReadOnlyList<MergedRow> Rows { get; init; }

    public MergeResult()
    {
    }

    [SetsRequiredMembers]
    public MergeResult(IReadOnlyList<ColumnInfo> columns, IReadOnlyList<MergedRow> rows)
    {
        Columns = columns;
        Rows = rows;
    }
}
