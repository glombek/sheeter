namespace Sheeter.Core.Joining;

/// <summary>
/// Counts surfaced for a single join step so that unmatched rows are visible to the user
/// rather than silently dropped.
/// </summary>
public sealed class JoinStats
{
    public required int LeftRowCount { get; init; }
    public required int RightRowCount { get; init; }
    public required int MatchedRowCount { get; init; }
    public required int LeftUnmatchedRowCount { get; init; }
    public required int RightUnmatchedRowCount { get; init; }
    public required int DuplicateRightKeyGroupCount { get; init; }
}
