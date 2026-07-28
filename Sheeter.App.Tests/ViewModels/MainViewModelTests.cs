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
        Path.Combine(Path.GetTempPath(), $"sheeter-app-test-{Guid.NewGuid():N}.sheeter.json");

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

        original.Filter.AddConditionCommand.Execute(null);
        original.Filter.Conditions[0].Field = "orders.Status";
        original.Filter.Conditions[0].Value = "Shipped";
        original.Filter.ApplyFilterCommand.Execute(null);

        original.EmailAction.SubjectTemplate = "Hello";
        original.EmailAction.BodyTemplate = "Body";
        original.EmailAction.ToField = "customers.Email";
        original.EmailAction.FromAddress = "from@example.com";
        original.EmailAction.OutputDirectory = "C:\\out";

        original.SaveProjectToFile(_projectPath);
        Assert.Null(original.Error);

        var reopened = new MainViewModel(registry);
        reopened.OpenProjectFromFile(_projectPath);

        Assert.Null(reopened.Error);
        Assert.Equal(2, reopened.DataSources.Sources.Count);
        Assert.NotNull(reopened.Join.Result);
        Assert.Equal(1, reopened.Join.Stats!.MatchedRowCount);
        Assert.Single(reopened.Filter.Conditions);
        Assert.NotNull(reopened.Filter.FilteredResult);
        Assert.Equal("Hello", reopened.EmailAction.SubjectTemplate);
        Assert.Equal("customers.Email", reopened.EmailAction.ToField);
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
}
