namespace Sheeter.Core.Actions;

/// <summary>
/// A single row (or the whole batch) failing to process. Recorded in the run summary rather than
/// aborting the rest of the run — one bad row must never take down the others.
/// </summary>
public sealed class ActionRowFailure
{
    /// <summary>Index into the source <c>MergeResult.Rows</c>, or null for a batch-level failure.</summary>
    public int? RowIndex { get; init; }

    public required string Message { get; init; }
}

/// <summary>Summary of one <see cref="IMergeAction"/> run against a <c>MergeResult</c>.</summary>
public sealed class ActionRunResult
{
    public required string ActionTypeId { get; init; }
    public required int SucceededCount { get; init; }
    public required IReadOnlyList<ActionRowFailure> Failures { get; init; }

    public bool HasFailures => Failures.Count > 0;
}
