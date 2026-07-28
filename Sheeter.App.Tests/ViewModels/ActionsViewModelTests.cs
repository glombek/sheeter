using Sheeter.App.ViewModels;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Email;
using Xunit;

namespace Sheeter.App.Tests.ViewModels;

public class ActionsViewModelTests
{
    private static ActionsViewModel Create()
    {
        var dataSources = new DataSourcesViewModel();
        var join = new JoinViewModel(dataSources);
        var filter = new FilterViewModel(join);
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            ConfigType = typeof(EmailActionConfig),
            CreateAction = config => new EmailMergeAction((EmailActionConfig)config),
        });

        return new ActionsViewModel(filter, registry);
    }

    [Fact]
    public void BuildActionEntries_ReturnsEmptyList_WhenNoActionsAdded()
    {
        var actions = Create();

        Assert.Empty(actions.BuildActionEntries());
    }

    [Fact]
    public void AddAction_AddsAndSelectsANewEmailEditor()
    {
        var actions = Create();

        actions.AddActionCommand.Execute(null);

        var added = Assert.Single(actions.Items);
        Assert.IsType<EmailActionViewModel>(added);
        Assert.Same(added, actions.SelectedAction);
    }

    [Fact]
    public void AddAction_Twice_BuildsTwoEntriesInOrder()
    {
        var actions = Create();
        actions.AddActionCommand.Execute(null);
        ((EmailActionViewModel)actions.Items[0]).SubjectTemplate = "First";
        actions.AddActionCommand.Execute(null);
        ((EmailActionViewModel)actions.Items[1]).SubjectTemplate = "Second";

        var entries = actions.BuildActionEntries();

        Assert.Equal(2, entries.Count);
        Assert.Equal("First", ((EmailActionConfig)entries[0].Config).SubjectTemplate);
        Assert.Equal("Second", ((EmailActionConfig)entries[1].Config).SubjectTemplate);
    }

    [Fact]
    public void RemoveAction_RemovesItAndReselectsTheFirstRemaining()
    {
        var actions = Create();
        actions.AddActionCommand.Execute(null);
        var first = actions.Items[0];
        actions.AddActionCommand.Execute(null);
        var second = actions.Items[1];

        actions.RemoveActionCommand.Execute(second);

        Assert.Single(actions.Items);
        Assert.Same(first, actions.SelectedAction);
    }

    [Fact]
    public void LoadFrom_RehydratesOneEditorPerEntry()
    {
        var actions = Create();
        var entry = new ActionEntry
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            Config = new EmailActionConfig
            {
                SubjectTemplate = "Subj",
                BodyTemplate = "Body",
                ToField = "Email",
                FromAddress = "a@b.com",
                OutputDirectory = "C:\\out",
            },
        };

        actions.LoadFrom([entry]);

        var editor = Assert.IsType<EmailActionViewModel>(Assert.Single(actions.Items));
        Assert.Equal("Subj", editor.SubjectTemplate);
        Assert.Same(editor, actions.SelectedAction);
        Assert.Null(actions.Error);
    }

    [Fact]
    public void LoadFrom_UnsupportedTypeId_SkipsItAndSetsANonFatalError()
    {
        var actions = Create();
        var entry = new ActionEntry { TypeId = "webhook.post", Config = new UnsupportedConfig() };

        actions.LoadFrom([entry]);

        Assert.Empty(actions.Items);
        Assert.NotNull(actions.Error);
        Assert.Contains("webhook.post", actions.Error);
    }

    private sealed class UnsupportedConfig : ActionConfig
    {
    }
}
