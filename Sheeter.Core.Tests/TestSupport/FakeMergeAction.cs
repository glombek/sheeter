using Sheeter.Core.Actions;
using Sheeter.Core.Model;

namespace Sheeter.Core.Tests.TestSupport;

/// <summary>Minimal <see cref="IMergeAction"/>/<see cref="ActionConfig"/> pair used to exercise the
/// registry and polymorphic project serialization without depending on a real built-in action.</summary>
public sealed class FakeActionConfig : ActionConfig
{
    public required string Greeting { get; init; }
}

public sealed class FakeMergeAction : IMergeAction
{
    public const string RegisteredTypeId = "test.fake";

    private readonly FakeActionConfig _config;

    public FakeMergeAction(FakeActionConfig config)
    {
        _config = config;
    }

    public string TypeId => RegisteredTypeId;
    public ActionScope Scope => ActionScope.PerRow;
    public string Greeting => _config.Greeting;

    public IReadOnlyList<string> GetReferencedFields() => [];

    public Task<ActionRunResult> RunAsync(MergeResult rows, ActionRunContext ctx, CancellationToken ct) =>
        Task.FromResult(new ActionRunResult { ActionTypeId = TypeId, SucceededCount = rows.Rows.Count, Failures = [] });

    public static ActionRegistry CreateRegistry()
    {
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = RegisteredTypeId,
            ConfigType = typeof(FakeActionConfig),
            CreateAction = config => new FakeMergeAction((FakeActionConfig)config),
        });
        return registry;
    }
}
