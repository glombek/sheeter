using System.Text.Json.Serialization;

namespace Sheeter.Core.Projects;

/// <summary>
/// Persisted mirror of <c>Sheeter.Core.Joining.JoinSource</c>: one side of a
/// <see cref="JoinNodeDefinition"/>, referencing a data source by name rather than embedding it,
/// so a saved join tree stays small and re-resolves against whatever the data sources loaded to.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(DataSourceRefJoinSourceDefinition), "dataSource")]
[JsonDerivedType(typeof(NestedJoinSourceDefinition), "nested")]
public abstract class JoinSourceDefinition
{
}

public sealed class DataSourceRefJoinSourceDefinition : JoinSourceDefinition
{
    public required string SourceName { get; init; }
}

public sealed class NestedJoinSourceDefinition : JoinSourceDefinition
{
    public required JoinNodeDefinition Node { get; init; }
}
