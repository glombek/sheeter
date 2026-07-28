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

    [Fact]
    public void ReplaceFile_SwapsInANewWorkbookUnderTheSameName_KeepingTheSameSheetSelected()
    {
        using var original = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(2, 1).Value = 1;
        });
        using var replacement = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(3, 1).Value = 2;
        });

        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(original.Path);
        viewModel.Sources[0].Name = "customers";
        var entry = viewModel.Sources[0];

        viewModel.ReplaceFile(entry, replacement.Path);

        Assert.Equal("customers", entry.Name); // untouched — this is what keeps Join/Filter config working
        Assert.Equal(replacement.Path, entry.FilePath);
        Assert.Equal("Sheet1", entry.SelectedSheetName);
        Assert.NotNull(entry.DataSource);
        Assert.Equal(2, entry.DataSource!.Rows.Count);
        Assert.Null(entry.LoadError);
    }

    [Fact]
    public void ReplaceFile_SheetNoLongerPresent_FallsBackToTheFirstAvailableSheet()
    {
        using var original = new WorkbookFile(sheet => sheet.Cell(1, 1).Value = "Id", sheetName: "Original");
        using var replacement = new WorkbookFile(sheet => sheet.Cell(1, 1).Value = "Id", sheetName: "Renamed");

        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(original.Path);
        var entry = viewModel.Sources[0];
        Assert.Equal("Original", entry.SelectedSheetName);

        viewModel.ReplaceFile(entry, replacement.Path);

        Assert.Equal("Renamed", entry.SelectedSheetName);
        Assert.NotNull(entry.DataSource);
    }

    [Fact]
    public void ReplaceFile_MissingReplacementPath_SetsLoadErrorWithoutThrowing()
    {
        using var original = new WorkbookFile(sheet => sheet.Cell(1, 1).Value = "Id");
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(original.Path);
        var entry = viewModel.Sources[0];

        viewModel.ReplaceFile(entry, "C:\\still-does-not-exist.xlsx");

        Assert.NotNull(entry.LoadError);
        Assert.Null(entry.DataSource);
    }

    [Fact]
    public void LoadFrom_ResolveMissingFileCallback_RecoversAMovedSource()
    {
        using var replacement = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(2, 1).Value = 1;
        });

        var viewModel = new DataSourcesViewModel();
        var seenDefinitions = new List<DataSourceDefinition>();

        viewModel.LoadFrom(
            [new DataSourceDefinition { Name = "customers", FilePath = "C:\\moved.xlsx", SheetName = "Sheet1" }],
            resolveMissingFile: definition =>
            {
                seenDefinitions.Add(definition);
                return replacement.Path;
            });

        var entry = Assert.Single(viewModel.Sources);
        Assert.Equal("customers", seenDefinitions.Single().Name);
        Assert.Null(entry.LoadError);
        Assert.NotNull(entry.DataSource);
        Assert.Equal(replacement.Path, entry.FilePath);
    }

    [Fact]
    public void LoadFrom_ResolveMissingFileCallbackReturnsNull_DegradesLikeNoCallbackWasGiven()
    {
        var viewModel = new DataSourcesViewModel();

        viewModel.LoadFrom(
            [new DataSourceDefinition { Name = "customers", FilePath = "C:\\moved.xlsx", SheetName = "Sheet1" }],
            resolveMissingFile: _ => null);

        var entry = Assert.Single(viewModel.Sources);
        Assert.NotNull(entry.LoadError);
        Assert.Null(entry.DataSource);
    }
}
