using Sheeter.Core.Templating;

namespace Sheeter.Core.Actions;

/// <summary>
/// Services and settings available to an <see cref="IMergeAction"/> while it runs. Shared across
/// all action types so none of them need to construct their own template renderer or guess at
/// where to write output.
/// </summary>
public sealed class ActionRunContext
{
    public required ITemplateRenderer TemplateRenderer { get; init; }

    /// <summary>Base directory actions should write output files under, if they produce any.</summary>
    public required string OutputDirectory { get; init; }
}
