using System.IO;
using Sheeter.App.Tests.TestSupport;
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

        return new ActionsViewModel(join, filter, registry);
    }

    /// <summary>Builds the tab over two loadable sources, so "Run All" has a real join stage to
    /// drive rather than the single-source pass-through.</summary>
    private static (ActionsViewModel actions, JoinViewModel join, FilterViewModel filter, WorkbookFile customers, WorkbookFile orders)
        CreateWithTwoLoadedSources()
    {
        var customers = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(1, 2).Value = "Email";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "alice@example.com";
            sheet.Cell(3, 1).Value = 2;
            sheet.Cell(3, 2).Value = "bob@example.com";
        });
        var orders = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "CustomerId";
            sheet.Cell(1, 2).Value = "Item";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "Widget";
            sheet.Cell(3, 1).Value = 2;
            sheet.Cell(3, 2).Value = "Gadget";
        });

        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(customers.Path);
        dataSources.Sources[0].Name = "customers";
        dataSources.AddDataSource(orders.Path);
        dataSources.Sources[1].Name = "orders";

        var join = new JoinViewModel(dataSources);
        var filter = new FilterViewModel(join);
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            ConfigType = typeof(EmailActionConfig),
            CreateAction = config => new EmailMergeAction((EmailActionConfig)config),
        });

        return (new ActionsViewModel(join, filter, registry), join, filter, customers, orders);
    }

    [Fact]
    public async Task RunAll_SingleSpreadsheetWithNoJoinAndNoFilter_RunsStraightFromDataSourcesToActions()
    {
        using var workbook = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Email";
            sheet.Cell(2, 1).Value = "alice@example.com";
            sheet.Cell(3, 1).Value = "bob@example.com";
        });

        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(workbook.Path);
        var join = new JoinViewModel(dataSources);
        var filter = new FilterViewModel(join);
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            ConfigType = typeof(EmailActionConfig),
            CreateAction = config => new EmailMergeAction((EmailActionConfig)config),
        });
        var actions = new ActionsViewModel(join, filter, registry);

        var outputDirectory = Path.Combine(Path.GetTempPath(), "sheeter-runall-" + Guid.NewGuid());
        try
        {
            actions.AddActionCommand.Execute(null);
            var email = (EmailActionViewModel)actions.Items[0];
            email.SubjectTemplate = "Hi";
            email.BodyTemplate = "<p>Hi</p>";
            email.ToField = "Email";
            email.FromAddress = "sender@example.com";
            email.OutputDirectory = outputDirectory;

            // No join is even possible here, and the Filter tab was never opened.
            Assert.False(join.RequiresJoin);
            Assert.Null(filter.FilteredResult);

            await actions.RunAllCommand.ExecuteAsync(null);

            Assert.Null(actions.Error);
            Assert.False(Assert.Single(actions.RunSummaries).HasFailures);
            Assert.Equal(2, Directory.GetFiles(outputDirectory, "*.eml").Length);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task RunAll_NoActionsConfigured_ReportsItWithoutRunningThePipeline()
    {
        var actions = Create();

        await actions.RunAllCommand.ExecuteAsync(null);

        Assert.NotNull(actions.Error);
        Assert.Empty(actions.RunSummaries);
    }

    [Fact]
    public async Task RunAll_AppliesTheJoinAndFilterThenRunsEveryAction()
    {
        var (actions, join, filter, customers, orders) = CreateWithTwoLoadedSources();
        var outputDirectory = Path.Combine(Path.GetTempPath(), "sheeter-runall-" + Guid.NewGuid());

        using (customers)
        using (orders)
        {
            try
            {
                join.LeftSource = join.AvailableSources[0];
                join.RightSource = join.AvailableSources[1];
                join.LeftKeyField = "Id";
                join.RightKeyField = "CustomerId";

                actions.AddActionCommand.Execute(null);
                var email = (EmailActionViewModel)actions.Items[0];
                email.SubjectTemplate = "Order for {{ customers.Email }}";
                email.BodyTemplate = "<p>{{ orders.Item }}</p>";
                email.ToField = "customers.Email";
                email.FromAddress = "sender@example.com";
                email.OutputDirectory = outputDirectory;

                // Neither the join nor the filter has been run by hand — Run All has to do both.
                Assert.Null(join.Result);
                Assert.Null(filter.FilteredResult);

                await actions.RunAllCommand.ExecuteAsync(null);

                Assert.Null(actions.Error);
                Assert.NotNull(join.Result);
                Assert.NotNull(filter.FilteredResult);

                var summary = Assert.Single(actions.RunSummaries);
                Assert.Equal("Email", summary.DisplayName);
                Assert.False(summary.HasFailures);
                Assert.Contains("2 succeeded", summary.Outcome);
                Assert.Contains("2 row(s)", actions.RunAllSummary);
                Assert.Equal(2, Directory.GetFiles(outputDirectory, "*.eml").Length);
            }
            finally
            {
                if (Directory.Exists(outputDirectory))
                {
                    Directory.Delete(outputDirectory, recursive: true);
                }
            }
        }
    }

    [Fact]
    public async Task RunAll_JoinNotConfigured_StopsWithTheJoinError()
    {
        var (actions, _, filter, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            actions.AddActionCommand.Execute(null);

            await actions.RunAllCommand.ExecuteAsync(null);

            Assert.NotNull(actions.Error);
            Assert.StartsWith("Join failed:", actions.Error);
            Assert.Null(filter.FilteredResult);
            Assert.Empty(actions.RunSummaries);
        }
    }

    [Fact]
    public async Task RunAll_OneMisconfiguredAction_IsReportedWithoutStoppingTheOthers()
    {
        var (actions, join, _, customers, orders) = CreateWithTwoLoadedSources();
        var outputDirectory = Path.Combine(Path.GetTempPath(), "sheeter-runall-" + Guid.NewGuid());

        using (customers)
        using (orders)
        {
            try
            {
                join.LeftSource = join.AvailableSources[0];
                join.RightSource = join.AvailableSources[1];
                join.LeftKeyField = "Id";
                join.RightKeyField = "CustomerId";

                // First action is missing a From address; second is fully configured.
                actions.AddActionCommand.Execute(null);
                var broken = (EmailActionViewModel)actions.Items[0];
                broken.ToField = "customers.Email";
                broken.OutputDirectory = outputDirectory;

                actions.AddActionCommand.Execute(null);
                var working = (EmailActionViewModel)actions.Items[1];
                working.SubjectTemplate = "Hi";
                working.BodyTemplate = "<p>Hi</p>";
                working.ToField = "customers.Email";
                working.FromAddress = "sender@example.com";
                working.OutputDirectory = outputDirectory;

                await actions.RunAllCommand.ExecuteAsync(null);

                Assert.Equal(2, actions.RunSummaries.Count);
                Assert.True(actions.RunSummaries[0].HasFailures);
                Assert.False(actions.RunSummaries[1].HasFailures);
                Assert.Contains("2 succeeded", actions.RunSummaries[1].Outcome);
                Assert.Contains("1 reported failures", actions.RunAllSummary);
            }
            finally
            {
                if (Directory.Exists(outputDirectory))
                {
                    Directory.Delete(outputDirectory, recursive: true);
                }
            }
        }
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

    private static ActionsViewModel CreateWithThreeEmailActions()
    {
        var actions = Create();
        foreach (var subject in new[] { "First", "Second", "Third" })
        {
            actions.AddActionCommand.Execute(null);
            ((EmailActionViewModel)actions.Items[^1]).SubjectTemplate = subject;
        }

        return actions;
    }

    private static string[] Subjects(ActionsViewModel actions) =>
        actions.Items.Cast<EmailActionViewModel>().Select(e => e.SubjectTemplate).ToArray();

    [Fact]
    public void MoveActionUpAndDown_ReordersTheSelectedActionAndKeepsItSelected()
    {
        var actions = CreateWithThreeEmailActions();
        var third = actions.Items[2];
        actions.SelectedAction = third;

        actions.MoveActionUpCommand.Execute(null);
        Assert.Equal(["First", "Third", "Second"], Subjects(actions));
        Assert.Same(third, actions.SelectedAction);

        actions.MoveActionUpCommand.Execute(null);
        Assert.Equal(["Third", "First", "Second"], Subjects(actions));

        actions.MoveActionDownCommand.Execute(null);
        Assert.Equal(["First", "Third", "Second"], Subjects(actions));
    }

    [Fact]
    public void MoveAction_IsDisabledAtTheEndsOfTheListAndWithNoSelection()
    {
        var actions = CreateWithThreeEmailActions();

        actions.SelectedAction = actions.Items[0];
        Assert.False(actions.MoveActionUpCommand.CanExecute(null));
        Assert.True(actions.MoveActionDownCommand.CanExecute(null));

        actions.SelectedAction = actions.Items[2];
        Assert.True(actions.MoveActionUpCommand.CanExecute(null));
        Assert.False(actions.MoveActionDownCommand.CanExecute(null));

        actions.SelectedAction = null;
        Assert.False(actions.MoveActionUpCommand.CanExecute(null));
        Assert.False(actions.MoveActionDownCommand.CanExecute(null));
    }

    [Fact]
    public void MoveAction_CanExecuteRefreshesWhenRemovingAnotherActionLeavesTheSelectionLast()
    {
        var actions = CreateWithThreeEmailActions();
        actions.SelectedAction = actions.Items[1];
        Assert.True(actions.MoveActionDownCommand.CanExecute(null));
        var downChanged = 0;
        actions.MoveActionDownCommand.CanExecuteChanged += (_, _) => downChanged++;

        actions.RemoveActionCommand.Execute(actions.Items[2]);

        Assert.True(downChanged > 0);
        Assert.False(actions.MoveActionDownCommand.CanExecute(null));
        Assert.True(actions.MoveActionUpCommand.CanExecute(null));
    }

    [Fact]
    public async Task RunAll_WhileRunning_MovingIsDisabledAndChangingTheListDoesNotBreakTheRun()
    {
        using var workbook = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Email";
            sheet.Cell(2, 1).Value = "alice@example.com";
        });
        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(workbook.Path);
        var join = new JoinViewModel(dataSources);
        var actions = new ActionsViewModel(join, new FilterViewModel(join), new ActionRegistry());

        var release = new TaskCompletionSource();
        var first = new BlockingEditor("First", release.Task);
        var second = new BlockingEditor("Second", Task.CompletedTask);
        actions.Items.Add(first);
        actions.Items.Add(second);
        actions.SelectedAction = second;
        Assert.True(actions.MoveActionUpCommand.CanExecute(null));
        var upChanged = 0;
        actions.MoveActionUpCommand.CanExecuteChanged += (_, _) => upChanged++;

        var run = actions.RunAllCommand.ExecuteAsync(null);

        // The first action is now awaiting, part-way through the loop.
        Assert.True(actions.IsRunningAll);
        Assert.True(upChanged > 0);
        Assert.False(actions.MoveActionUpCommand.CanExecute(null));
        Assert.False(actions.MoveActionDownCommand.CanExecute(null));

        // Even a change that doesn't go through the move commands mustn't break the loop.
        actions.Items.Move(1, 0);
        release.SetResult();
        await run;

        Assert.Null(actions.Error);
        Assert.Equal(["First", "Second"], actions.RunSummaries.Select(r => r.DisplayName));
        Assert.Equal(1, first.Runs);
        Assert.Equal(1, second.Runs);
        Assert.False(actions.IsRunningAll);
        Assert.True(actions.MoveActionDownCommand.CanExecute(null));
    }

    /// <summary>An editor whose run waits on <c>gate</c>, so a test can act mid-"Run All".</summary>
    private sealed class BlockingEditor(string displayName, Task gate) : IActionEditorViewModel
    {
        public string DisplayName => displayName;

        public int Runs { get; private set; }

        public ActionEntry BuildEntry() => new() { TypeId = "test.blocking", Config = new UnsupportedConfig() };

        public void LoadFrom(ActionEntry entry)
        {
        }

        public async Task<ActionRunResult> RunAsync(Sheeter.Core.Model.MergeResult rows, CancellationToken ct)
        {
            await gate;
            Runs++;
            return new ActionRunResult { ActionTypeId = "test.blocking", SucceededCount = rows.Rows.Count, Failures = [] };
        }
    }

    [Fact]
    public void Reordering_IsKeptThroughSaveAndOpen()
    {
        var actions = CreateWithThreeEmailActions();
        actions.SelectedAction = actions.Items[2];
        actions.MoveActionUpCommand.Execute(null);

        var reopened = Create();
        reopened.LoadFrom(actions.BuildActionEntries());

        Assert.Equal(["First", "Third", "Second"], Subjects(reopened));
    }

    [Fact]
    public async Task RunAll_RunsTheActionsInTheirReorderedOrder()
    {
        var (actions, join, _, customers, orders) = CreateWithTwoLoadedSources();
        var outputDirectory = Path.Combine(Path.GetTempPath(), "sheeter-runall-order-" + Guid.NewGuid());

        using (customers)
        using (orders)
        {
            try
            {
                join.LeftSource = join.AvailableSources[0];
                join.RightSource = join.AvailableSources[1];
                join.LeftKeyField = "Id";
                join.RightKeyField = "CustomerId";

                // Added broken first, then moved below the working one.
                actions.AddActionCommand.Execute(null);
                var broken = (EmailActionViewModel)actions.Items[0];
                broken.ToField = "customers.Email";
                broken.OutputDirectory = outputDirectory;

                actions.AddActionCommand.Execute(null);
                var working = (EmailActionViewModel)actions.Items[1];
                working.SubjectTemplate = "Hi";
                working.BodyTemplate = "<p>Hi</p>";
                working.ToField = "customers.Email";
                working.FromAddress = "sender@example.com";
                working.OutputDirectory = outputDirectory;

                actions.SelectedAction = working;
                actions.MoveActionUpCommand.Execute(null);

                await actions.RunAllCommand.ExecuteAsync(null);

                Assert.Equal(2, actions.RunSummaries.Count);
                Assert.False(actions.RunSummaries[0].HasFailures);
                Assert.True(actions.RunSummaries[1].HasFailures);
            }
            finally
            {
                if (Directory.Exists(outputDirectory))
                {
                    Directory.Delete(outputDirectory, recursive: true);
                }
            }
        }
    }
}
