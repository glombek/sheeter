using Sheeter.Core.Actions;
using Sheeter.Core.Filtering;

namespace Sheeter.Core.Projects;

/// <summary>The full contents of a saved <c>.sheeter.json</c> project file.</summary>
public sealed class SheeterProject
{
    public required IReadOnlyList<DataSourceDefinition> DataSources { get; init; }
    public JoinNodeDefinition? Join { get; init; }
    public FilterGroup? Filter { get; init; }
    public required IReadOnlyList<ActionEntry> Actions { get; init; }
}
