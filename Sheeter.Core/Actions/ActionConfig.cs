namespace Sheeter.Core.Actions;

/// <summary>
/// Base type for a configured action's persisted settings (e.g. <c>EmailActionConfig</c>).
/// Concrete subtypes are plain data and are resolved to/from JSON via the type discriminator
/// on the enclosing <see cref="ActionEntry"/>, not via attributes on this base class, so that
/// new action types can register themselves at runtime instead of being fixed at compile time.
/// </summary>
public abstract class ActionConfig
{
}
