using Sheeter.Core.Model;

namespace Sheeter.Core.Actions;

/// <summary>
/// One pluggable output step run against a <see cref="MergeResult"/> (email generation, webhook
/// push, spreadsheet export, ...). The join/filter pipeline produces a <see cref="MergeResult"/>
/// without any knowledge of which actions, if any, will run against it — new output types are
/// added as new <see cref="IMergeAction"/> implementations, never as special cases in Core.
/// </summary>
public interface IMergeAction
{
    /// <summary>Stable identifier used as the JSON type discriminator for saved projects, e.g. "email.generate".</summary>
    string TypeId { get; }

    ActionScope Scope { get; }

    /// <summary>Merged field names this action's configuration references, for validation/autocomplete against the current schema.</summary>
    IReadOnlyList<string> GetReferencedFields();

    Task<ActionRunResult> RunAsync(MergeResult rows, ActionRunContext ctx, CancellationToken ct);
}
