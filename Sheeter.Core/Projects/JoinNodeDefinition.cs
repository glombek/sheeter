using Sheeter.Core.Joining;

namespace Sheeter.Core.Projects;

/// <summary>Persisted mirror of <c>Sheeter.Core.Joining.JoinNode</c>, referencing sources by name.</summary>
public sealed class JoinNodeDefinition
{
    public required JoinSourceDefinition Left { get; init; }
    public required JoinSourceDefinition Right { get; init; }
    public required string LeftKeyField { get; init; }
    public required string RightKeyField { get; init; }
    public required JoinType JoinType { get; init; }
    public DuplicateKeyMode DuplicateKeyMode { get; init; } = DuplicateKeyMode.RowMultiplication;
}
