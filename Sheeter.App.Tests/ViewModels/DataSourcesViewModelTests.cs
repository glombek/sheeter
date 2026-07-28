using Sheeter.App.Models;
using Sheeter.App.Tests.TestSupport;
using Sheeter.App.ViewModels;
using Sheeter.Core.Model;
using Sheeter.Core.Projects;
using Xunit;

namespace Sheeter.App.Tests.ViewModels;

public class DataSourcesViewModelTests
{
    [Fact]
    public void BuildDefinitions_CapturesFileSheetAndColumnTypesForEachLoadedSource()
    {
        using var workbook = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(1, 2).Value = "Name";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "Alice";
        });

        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);
        viewModel.Sources[0].Name = "customers";

        var definitions = viewModel.BuildDefinitions();

        var definition = Assert.Single(definitions);
        Assert.Equal("customers", definition.Name);
        Assert.Equal(workbook.Path, definition.FilePath);
        Assert.Equal("Sheet1", definition.SheetName);
        Assert.Equal(ColumnType.Number, definition.ColumnTypeOverrides!["Id"]);
        Assert.Equal(ColumnType.String, definition.ColumnTypeOverrides!["Name"]);
    }

    [Fact]
    public void BuildDefinitions_SkipsSourcesThatHaveNotLoaded()
    {
        var viewModel = new DataSourcesViewModel();
        viewModel.Sources.Add(new DataSourceEntry { Name = "unloaded", FilePath = "missing.xlsx" });

        Assert.Empty(viewModel.BuildDefinitions());
    }

    [Fact]
    public void LoadFrom_RereadsWorkbookAndReappliesColumnTypeOverrides()
    {
        using var workbook = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Code";
            sheet.Cell(2, 1).Value = "ABC123"; // naturally infers as String; override forces it to Number
        });

        var viewModel = new DataSourcesViewModel();
        viewModel.LoadFrom([
            new DataSourceDefinition
            {
                Name = "codes",
                FilePath = workbook.Path,
                SheetName = "Sheet1",
                ColumnTypeOverrides = new Dictionary<string, ColumnType> { ["Code"] = ColumnType.Number },
            },
        ]);

        var entry = Assert.Single(viewModel.Sources);
        Assert.Equal("codes", entry.Name);
        Assert.NotNull(entry.DataSource);
        Assert.Equal(ColumnType.Number, entry.DataSource!.Columns.Single(c => c.Name == "Code").Type);
        Assert.Same(entry, viewModel.SelectedSource);
    }

    [Fact]
    public void LoadFrom_MissingFile_SurfacesPerSourceLoadErrorWithoutThrowing()
    {
        var viewModel = new DataSourcesViewModel();

        viewModel.LoadFrom([
            new DataSourceDefinition { Name = "gone", FilePath = "C:\\does-not-exist.xlsx", SheetName = "Sheet1" },
        ]);

        var entry = Assert.Single(viewModel.Sources);
        Assert.NotNull(entry.LoadError);
        Assert.Null(entry.DataSource);
    }

    [Fact]
    public void LoadFrom_ClearsPreviouslyLoadedSources()
    {
        using var workbook = new WorkbookFile(sheet => sheet.Cell(1, 1).Value = "Id");
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);
        Assert.Single(viewModel.Sources);

        viewModel.LoadFrom([]);

        Assert.Empty(viewModel.Sources);
    }
}
