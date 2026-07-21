using Sheeter.Core.Model;

namespace Sheeter.Core.Projects;

/// <summary>
/// Persisted reference to a loaded spreadsheet: enough to re-open and re-read the file, plus any
/// column type overrides the user chose. The actual rows are never saved into the project file —
/// they live in the source workbook and are re-read from <see cref="FilePath"/> on load.
/// </summary>
public sealed class DataSourceDefinition
{
    public required string Name { get; init; }
    public required string FilePath { get; init; }
    public required string SheetName { get; init; }
    public IReadOnlyDictionary<string, ColumnType>? ColumnTypeOverrides { get; init; }
}
