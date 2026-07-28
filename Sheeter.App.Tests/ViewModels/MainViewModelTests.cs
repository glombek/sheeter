using System.IO;
using Sheeter.App.Tests.TestSupport;
using Sheeter.App.ViewModels;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Email;
using Xunit;

namespace Sheeter.App.Tests.ViewModels;

public class MainViewModelTests : IDisposable
{
    private readonly string _projectPath =
        Path.Combine(Path.GetTempPath(), $"sheeter-app-test-{Guid.NewGuid():N}.shtr");

    public void Dispose()
    {
        if (File.Exists(_projectPath))
        {
            File.Delete(_projectPath);
        }
    }

    private static ActionRegistry CreateRegistry()
    {
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            ConfigType = typeof(EmailActionConfig),
            CreateAction = config => new EmailMergeAction((EmailActionConfig)config),
        });
        return registry;
    }

    [Fact]
    public void SaveThenOpen_RoundTripsTheWholePipelineAcrossTwoViewModelInstances()
    {
        using var customers = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(1, 2).Value = "Email";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "alice@example.com";
        });
        using var orders = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "CustomerId";
            sheet.Cell(1, 2).Value = "Status";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "Shipped";
        });

        var registry = CreateRegistry();
        var original = new MainViewModel(registry);
        original.DataSources.AddDataSource(customers.Path);
        original.DataSources.Sources[0].Name = "customers";
        original.DataSources.AddDataSource(orders.Path);
        original.DataSources.Sources[1].Name = "orders";

        original.Join.LeftSource = original.DataSources.Sources[0];
        original.Join.RightSource = original.DataSources.Sources[1];
        original.Join.LeftKeyField = "Id";
        original.Join.RightKeyField = "CustomerId";

        original.Filter.RootGroup.AddConditionCommand.Execute(null);
        original.Filter.RootGroup.Conditions[0].Field = "orders.Status";
        original.Filter.RootGroup.Conditions[0].Value = "Shipped";
        original.Filter.ApplyFilterCommand.Execute(null);

        original.Actions.AddActionCommand.Execute(null);
        var emailAction = Assert.IsType<EmailActionViewModel>(original.Actions.Items[0]);
        emailAction.SubjectTemplate = "Hello";
        emailAction.BodyTemplate = "Body";
        emailAction.ToField = "customers.Email";
        emailAction.FromAddress = "from@example.com";
        emailAction.OutputDirectory = "C:\\out";

        original.SaveProjectToFile(_projectPath);
        Assert.Null(original.Error);

        var reopened = new MainViewModel(registry);
        reopened.OpenProjectFromFile(_projectPath);

        Assert.Null(reopened.Error);
        Assert.Equal(2, reopened.DataSources.Sources.Count);
        Assert.NotNull(reopened.Join.Result);
        Assert.Equal(1, reopened.Join.Stats!.MatchedRowCount);
        Assert.Single(reopened.Filter.RootGroup.Conditions);
        Assert.NotNull(reopened.Filter.FilteredResult);
        var reopenedEmailAction = Assert.IsType<EmailActionViewModel>(Assert.Single(reopened.Actions.Items));
        Assert.Equal("Hello", reopenedEmailAction.SubjectTemplate);
        Assert.Equal("customers.Email", reopenedEmailAction.ToField);
    }

    [Fact]
    public void SaveProjectToFile_SetsCurrentProjectPathAndSavedMessage()
    {
        var mainViewModel = new MainViewModel(CreateRegistry());

        mainViewModel.SaveProjectToFile(_projectPath);

        Assert.Null(mainViewModel.Error);
        Assert.Equal(_projectPath, mainViewModel.CurrentProjectPath);
        Assert.Equal("Saved", mainViewModel.SavedMessage);
    }

    [Fact]
    public void OpenProjectFromFile_SetsCurrentProjectPath()
    {
        new MainViewModel(CreateRegistry()).SaveProjectToFile(_projectPath);

        var reopened = new MainViewModel(CreateRegistry());
        reopened.OpenProjectFromFile(_projectPath);

        Assert.Null(reopened.Error);
        Assert.Equal(_projectPath, reopened.CurrentProjectPath);
    }

    [Fact]
    public void OpenProjectFromFile_MalformedJson_SetsErrorInsteadOfThrowing()
    {
        File.WriteAllText(_projectPath, "{ not json");
        var mainViewModel = new MainViewModel(CreateRegistry());

        mainViewModel.OpenProjectFromFile(_projectPath);

        Assert.NotNull(mainViewModel.Error);
    }

    [Fact]
    public void OpenProjectFromFile_MissingFile_SetsErrorInsteadOfThrowing()
    {
        var mainViewModel = new MainViewModel(CreateRegistry());

        mainViewModel.OpenProjectFromFile("C:\\does-not-exist.sheeter.json");

        Assert.NotNull(mainViewModel.Error);
    }

    private (WorkbookFile orders, WorkbookFile customers) SaveProjectReferencingTwoSources(MainViewModel original)
    {
        var orders = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "CustomerId";
            sheet.Cell(1, 2).Value = "Status";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "Shipped";
        });
        var customers = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(2, 1).Value = 1;
        });

        original.DataSources.AddDataSource(customers.Path);
        original.DataSources.Sources[0].Name = "customers";
        original.DataSources.AddDataSource(orders.Path);
        original.DataSources.Sources[1].Name = "orders";
        original.Join.LeftSource = original.DataSources.Sources[0];
        original.Join.RightSource = original.DataSources.Sources[1];
        original.Join.LeftKeyField = "Id";
        original.Join.RightKeyField = "CustomerId";
        original.SaveProjectToFile(_projectPath);

        return (orders, customers);
    }

    [Fact]
    public void OpenProjectFromFile_ResolveMissingFileCallback_RecoversAMovedSpreadsheet()
    {
        var registry = CreateRegistry();
        var (orders, customers) = SaveProjectReferencingTwoSources(new MainViewModel(registry));
        using var _orders = orders;

        // Simulate "customers.xlsx" having moved: delete the path the saved project still
        // references and offer a different path (the "moved" copy) via the callback instead.
        using var moved = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(2, 1).Value = 1;
        });
        customers.Dispose();

        var reopened = new MainViewModel(registry);
        reopened.OpenProjectFromFile(_projectPath, resolveMissingFile: _ => moved.Path);

        Assert.Null(reopened.Error);
        Assert.NotNull(reopened.Join.Result);
        Assert.Equal(1, reopened.Join.Stats!.MatchedRowCount);
    }

    [Fact]
    public void OpenProjectFromFile_DecliningRecovery_PreservesJoinConfigWithoutLiveData()
    {
        var registry = CreateRegistry();
        var (orders, customers) = SaveProjectReferencingTwoSources(new MainViewModel(registry));
        using var _orders = orders;

        customers.Dispose(); // file now gone, and no replacement is offered

        var reopened = new MainViewModel(registry);
        reopened.OpenProjectFromFile(_projectPath, resolveMissingFile: _ => null);

        Assert.Null(reopened.Error); // a broken source is not a whole-project failure
        Assert.Equal("Id", reopened.Join.LeftKeyField);
        Assert.Equal("CustomerId", reopened.Join.RightKeyField);
        Assert.NotNull(reopened.Join.Error);
        Assert.Null(reopened.Join.Result);
    }
}
