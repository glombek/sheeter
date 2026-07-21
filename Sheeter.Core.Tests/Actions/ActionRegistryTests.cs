using Sheeter.Core.Actions;
using Sheeter.Core.Tests.TestSupport;
using Xunit;

namespace Sheeter.Core.Tests.Actions;

public class ActionRegistryTests
{
    [Fact]
    public void Register_ThenCreateAction_BuildsConfiguredAction()
    {
        var registry = FakeMergeAction.CreateRegistry();
        var entry = new ActionEntry
        {
            TypeId = FakeMergeAction.RegisteredTypeId,
            Config = new FakeActionConfig { Greeting = "hi" },
        };

        var action = registry.CreateAction(entry);

        Assert.IsType<FakeMergeAction>(action);
        Assert.Equal("hi", ((FakeMergeAction)action).Greeting);
    }

    [Fact]
    public void Register_DuplicateTypeId_Throws()
    {
        var registry = FakeMergeAction.CreateRegistry();

        Assert.Throws<ActionException>(() => registry.Register(new ActionTypeRegistration
        {
            TypeId = FakeMergeAction.RegisteredTypeId,
            ConfigType = typeof(FakeActionConfig),
            CreateAction = config => new FakeMergeAction((FakeActionConfig)config),
        }));
    }

    [Fact]
    public void Register_ConfigTypeNotAnActionConfig_Throws()
    {
        var registry = new ActionRegistry();

        Assert.Throws<ActionException>(() => registry.Register(new ActionTypeRegistration
        {
            TypeId = "bad",
            ConfigType = typeof(string),
            CreateAction = _ => throw new NotSupportedException(),
        }));
    }

    [Fact]
    public void Get_UnknownTypeId_Throws()
    {
        var registry = new ActionRegistry();

        Assert.Throws<ActionException>(() => registry.Get("nope"));
    }

    [Fact]
    public void TryGet_UnknownTypeId_ReturnsFalse()
    {
        var registry = new ActionRegistry();

        Assert.False(registry.TryGet("nope", out _));
    }
}
