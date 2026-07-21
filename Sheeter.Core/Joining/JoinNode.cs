namespace Sheeter.Core.Joining;

/// <summary>
/// A single join step: pairs a left and right <see cref="JoinSource"/> (either a raw data
/// source or another nested join) on a key field from each side. Chaining is achieved by
/// wrapping a <see cref="JoinNode"/> in a <see cref="NestedJoinSource"/> as the left or right
/// side of another <see cref="JoinNode"/>.
/// </summary>
public sealed class JoinNode
{
    public required JoinSource Left { get; init; }
    public required JoinSource Right { get; init; }
    public required string LeftKeyField { get; init; }
    public required string RightKeyField { get; init; }
    public required JoinType JoinType { get; init; }
    public DuplicateKeyMode DuplicateKeyMode { get; init; } = DuplicateKeyMode.RowMultiplication;
}
