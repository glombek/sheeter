using Sheeter.Core.Model;

namespace Sheeter.Core.Joining;

public sealed class JoinExecutionResult
{
    public required MergeResult Result { get; init; }
    public required JoinStats Stats { get; init; }
}
