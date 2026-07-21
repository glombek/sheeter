namespace Sheeter.Core.Actions;

/// <summary>
/// One configured action as persisted in a saved project: a stable <see cref="TypeId"/>
/// discriminator plus its type-specific <see cref="Config"/>. Serialized via
/// <c>ActionEntryJsonConverter</c>, which resolves <see cref="Config"/>'s CLR type from an
/// <see cref="ActionRegistry"/> at read time.
/// </summary>
public sealed class ActionEntry
{
    public required string TypeId { get; init; }
    public required ActionConfig Config { get; init; }
}
