using System.Diagnostics.CodeAnalysis;
using Sheeter.Core.Model;

namespace Sheeter.Core.DataSources;

public sealed class DataSource
{
    public required string Name { get; init; }
    public required string FilePath { get; init; }
    public required string SheetName { get; init; }
    public required IReadOnlyList<ColumnInfo> Columns { get; init; }
    public required IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows { get; init; }

    public DataSource()
    {
    }

    [SetsRequiredMembers]
    public DataSource(
        string name,
        string filePath,
        string sheetName,
        IReadOnlyList<ColumnInfo> columns,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rows)
    {
        Name = name;
        FilePath = filePath;
        SheetName = sheetName;
        Columns = columns;
        Rows = rows;
    }
}
