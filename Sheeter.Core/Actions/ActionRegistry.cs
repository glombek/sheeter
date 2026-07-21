namespace Sheeter.Core.Actions;

/// <summary>
/// Maps an action's <c>typeId</c> to its config CLR type (for JSON deserialization) and a factory
/// that builds a configured <see cref="IMergeAction"/> from that config. Not static: the app
/// composes one instance at startup and registers each built-in action type against it, which
/// keeps the registry mockable/extendable in tests instead of relying on process-wide state.
/// </summary>
public sealed class ActionTypeRegistration
{
    public required string TypeId { get; init; }
    public required Type ConfigType { get; init; }
    public required Func<ActionConfig, IMergeAction> CreateAction { get; init; }
}

public sealed class ActionRegistry
{
    private readonly Dictionary<string, ActionTypeRegistration> _registrations = new();

    public void Register(ActionTypeRegistration registration)
    {
        if (string.IsNullOrWhiteSpace(registration.TypeId))
        {
            throw new ActionException("Action type registration requires a non-empty TypeId.");
        }

        if (!typeof(ActionConfig).IsAssignableFrom(registration.ConfigType))
        {
            throw new ActionException(
                $"Config type '{registration.ConfigType.Name}' for action '{registration.TypeId}' must derive from {nameof(ActionConfig)}.");
        }

        if (!_registrations.TryAdd(registration.TypeId, registration))
        {
            throw new ActionException($"An action type is already registered for typeId '{registration.TypeId}'.");
        }
    }

    public bool TryGet(string typeId, out ActionTypeRegistration? registration) =>
        _registrations.TryGetValue(typeId, out registration);

    public ActionTypeRegistration Get(string typeId) =>
        _registrations.TryGetValue(typeId, out var registration)
            ? registration
            : throw new ActionException($"No action type registered for typeId '{typeId}'.");

    public IMergeAction CreateAction(ActionEntry entry) => Get(entry.TypeId).CreateAction(entry.Config);

    public IReadOnlyCollection<string> RegisteredTypeIds => _registrations.Keys;
}
