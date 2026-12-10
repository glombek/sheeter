using Sheeter.App.Models;
using Sheeter.App.Tests.TestSupport;
using Sheeter.App.ViewModels;
using Sheeter.Core.Filtering;
using Sheeter.Core.Model;
using Sheeter.Core.Projects;
using Xunit;

namespace Sheeter.App.Tests.ViewModels;

public class DataSourcesViewModelTests
{
    [Fact]
    public void BuildDefinitions_CapturesFileAndSheetForEachLoadedSource_WithoutInferredTypes()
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
        // Nothing was overridden, so there are no types to save: they're inferred again on open.
        Assert.Null(definition.ColumnTypeOverrides);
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

        Assert.NotEmpty(entry.Columns);

        viewModel.ReplaceFile(entry, "C:\\still-does-not-exist.xlsx");

        Assert.NotNull(entry.LoadError);
        Assert.Null(entry.DataSource);
        Assert.Null(entry.PreviewTable);
        // The previous file's columns (and their type pickers) go with its data.
        Assert.Empty(entry.Columns);
    }

    [Fact]
    public void Load_WithNoSheetSelected_ClearsThePreviousDataAndColumns()
    {
        using var workbook = new WorkbookFile(sheet => sheet.Cell(1, 1).Value = "Id");
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);
        var entry = viewModel.Sources[0];
        Assert.NotEmpty(entry.Columns);

        entry.SelectedSheetName = null;
        entry.Load();

        Assert.Equal("Select a sheet first.", entry.LoadError);
        Assert.Null(entry.DataSource);
        Assert.Null(entry.PreviewTable);
        Assert.Empty(entry.Columns);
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

    /// <summary>A quantity column with an "n/a" in it: mixed, so it's read as text.</summary>
    private static WorkbookFile QuantitiesWorkbook(string third = "n/a") => new(sheet =>
    {
        sheet.Cell(1, 1).Value = "Item";
        sheet.Cell(1, 2).Value = "Qty";
        sheet.Cell(2, 1).Value = "Apple";
        sheet.Cell(2, 2).Value = 9;
        sheet.Cell(3, 1).Value = "Banana";
        sheet.Cell(3, 2).Value = 10;
        sheet.Cell(4, 1).Value = "Cherry";
        sheet.Cell(4, 2).SetValue(third);
    });

    [Fact]
    public void Columns_ShowInferredTypesAndFlagMixedColumns()
    {
        using var workbook = QuantitiesWorkbook();
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);

        var qty = viewModel.Sources[0].Columns.Single(c => c.Name == "Qty");
        Assert.Equal(ColumnType.String, qty.InferredType);
        Assert.Equal(ColumnType.String, qty.Type);
        Assert.True(qty.HasMixedValues);
        Assert.False(qty.IsOverridden);
        Assert.False(viewModel.Sources[0].Columns.Single(c => c.Name == "Item").HasMixedValues);
    }

    [Fact]
    public void TypeOptions_LabelTheInferredType_AndWarnOnItWhenTheColumnHasMixedValues()
    {
        using var workbook = QuantitiesWorkbook();
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);
        var columns = viewModel.Sources[0].Columns;

        var qty = columns.Single(c => c.Name == "Qty");
        Assert.Equal(
            ["\u26A0 String (inferred)", "Number", "Date", "Boolean"],
            qty.Options.Select(o => o.DisplayText));
        Assert.Equal([ColumnType.String], qty.Options.Where(o => o.IsInferred).Select(o => o.Type));
        Assert.Equal("\u26A0 String (inferred)", qty.SelectedOption!.DisplayText);

        var item = columns.Single(c => c.Name == "Item");
        Assert.Equal(
            ["String (inferred)", "Number", "Date", "Boolean"],
            item.Options.Select(o => o.DisplayText));
        Assert.Null(item.MixedValuesNote);
    }

    [Fact]
    public void TypeOptions_LabelANonTextInferredType()
    {
        using var workbook = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Qty";
            sheet.Cell(2, 1).Value = 9;
            sheet.Cell(3, 1).Value = 10;
        });
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);

        var qty = viewModel.Sources[0].Columns.Single(c => c.Name == "Qty");
        Assert.Equal(
            ["String", "Number (inferred)", "Date", "Boolean"],
            qty.Options.Select(o => o.DisplayText));
        Assert.Equal("Number (inferred)", qty.SelectedOption!.DisplayText);
    }

    [Fact]
    public void PickingAnOption_SetsTheTypeAndTheOverride()
    {
        using var workbook = QuantitiesWorkbook();
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);
        var entry = viewModel.Sources[0];
        var qty = entry.Columns.Single(c => c.Name == "Qty");
        var changed = new List<string?>();
        qty.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        qty.SelectedOption = qty.Options.Single(o => o.Type == ColumnType.Number);

        Assert.Equal(ColumnType.Number, qty.Type);
        Assert.Equal("Number", qty.SelectedOption!.DisplayText);
        Assert.True(qty.IsOverridden);
        Assert.Contains(nameof(ColumnTypeEntry.SelectedOption), changed);
        Assert.Equal(ColumnType.Number, entry.TypeOverrides["Qty"]);
        Assert.Equal(ColumnType.Number, entry.DataSource!.Columns.Single(c => c.Name == "Qty").Type);

        qty.SelectedOption = qty.Options.Single(o => o.IsInferred);

        Assert.Equal(ColumnType.String, qty.Type);
        Assert.Empty(entry.TypeOverrides);
    }

    [Fact]
    public void SetTypeOverrides_RebuildsThePreview_AfterApplyingTheOverrides()
    {
        using var workbook = QuantitiesWorkbook();
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);
        var entry = viewModel.Sources[0];
        var previewBefore = entry.PreviewTable;

        entry.SetTypeOverrides(new Dictionary<string, ColumnType> { ["Qty"] = ColumnType.Number });

        // The preview's headers hold the type pickers, so it's rebuilt to pick up the new ones.
        Assert.NotNull(entry.PreviewTable);
        Assert.NotSame(previewBefore, entry.PreviewTable);
        Assert.Equal(ColumnType.Number, entry.FindColumn("qty")!.Type);
    }

    [Fact]
    public void OverridingAColumnType_ReRunsTheFilterWithNumericComparison()
    {
        using var workbook = QuantitiesWorkbook();
        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(workbook.Path);
        var join = new JoinViewModel(dataSources);
        var filter = new FilterViewModel(join);
        filter.RootGroup.AddConditionCommand.Execute(null);
        filter.RootGroup.Conditions[0].Field = "Qty";
        filter.RootGroup.Conditions[0].Operator = FilterOperator.GreaterThan;
        filter.RootGroup.Conditions[0].Value = "5";

        // As text, "10" sorts before "5" and "n/a" after it.
        Assert.Equal(["Apple", "Cherry"], filter.GetRowsForActions()!.Rows.Select(r => r["Item"]));

        dataSources.Sources[0].Columns.Single(c => c.Name == "Qty").Type = ColumnType.Number;

        Assert.Equal(ColumnType.Number, dataSources.Sources[0].DataSource!.Columns.Single(c => c.Name == "Qty").Type);
        Assert.Equal(["Apple", "Banana"], filter.GetRowsForActions()!.Rows.Select(r => r["Item"]));
    }

    [Fact]
    public void AnOverride_IsSavedAndReopened()
    {
        using var workbook = QuantitiesWorkbook();
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);
        viewModel.Sources[0].Columns.Single(c => c.Name == "Qty").Type = ColumnType.Number;

        var definitions = viewModel.BuildDefinitions();
        Assert.Equal(ColumnType.Number, definitions[0].ColumnTypeOverrides!["Qty"]);

        var reopened = new DataSourcesViewModel();
        reopened.LoadFrom(definitions);

        var qty = reopened.Sources[0].Columns.Single(c => c.Name == "Qty");
        Assert.Equal(ColumnType.Number, qty.Type);
        Assert.True(qty.IsOverridden);
        Assert.Equal(ColumnType.Number, reopened.Sources[0].DataSource!.Columns.Single(c => c.Name == "Qty").Type);
        // Saved types that match what's inferred aren't treated as overrides.
        Assert.False(reopened.Sources[0].Columns.Single(c => c.Name == "Item").IsOverridden);
    }

    [Fact]
    public void AnOverride_SurvivesReplacingTheFileWhenTheColumnStillExists()
    {
        using var original = QuantitiesWorkbook();
        using var replacement = QuantitiesWorkbook(third: "unknown");
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(original.Path);
        var entry = viewModel.Sources[0];
        entry.Columns.Single(c => c.Name == "Qty").Type = ColumnType.Number;

        viewModel.ReplaceFile(entry, replacement.Path);

        Assert.Equal(ColumnType.Number, entry.Columns.Single(c => c.Name == "Qty").Type);
        Assert.Equal(ColumnType.Number, entry.DataSource!.Columns.Single(c => c.Name == "Qty").Type);
    }

    [Fact]
    public void AnOverride_IsKeptWhileItsColumnIsMissing_AndReappliedWhenItComesBack()
    {
        using var original = QuantitiesWorkbook();
        using var withoutQty = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Item";
            sheet.Cell(2, 1).Value = "Apple";
        });
        using var withQtyAgain = QuantitiesWorkbook(third: "unknown");
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(original.Path);
        var entry = viewModel.Sources[0];
        entry.Columns.Single(c => c.Name == "Qty").Type = ColumnType.Number;

        viewModel.ReplaceFile(entry, withoutQty.Path);

        Assert.DoesNotContain(entry.Columns, c => c.Name == "Qty");
        Assert.Equal(ColumnType.Number, entry.TypeOverrides["Qty"]);
        // Saved too, so it isn't lost by saving the project while the column is missing.
        Assert.Equal(ColumnType.Number, viewModel.BuildDefinitions()[0].ColumnTypeOverrides!["Qty"]);

        viewModel.ReplaceFile(entry, withQtyAgain.Path);

        var qty = entry.Columns.Single(c => c.Name == "Qty");
        Assert.Equal(ColumnType.Number, qty.Type);
        Assert.True(qty.IsOverridden);
        Assert.Equal(ColumnType.Number, entry.DataSource!.Columns.Single(c => c.Name == "Qty").Type);
    }

    [Fact]
    public void Reopening_AfterTheWorkbookChanges_InfersUnoverriddenColumnsAgain_AndKeepsOverrides()
    {
        using var workbook = QuantitiesWorkbook(); // Qty has an "n/a", so it's read as text
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);
        viewModel.Sources[0].Columns.Single(c => c.Name == "Item").Type = ColumnType.Number;
        Assert.Equal(ColumnType.String, viewModel.Sources[0].Columns.Single(c => c.Name == "Qty").Type);

        var definitions = viewModel.BuildDefinitions();
        Assert.Equal(["Item"], definitions[0].ColumnTypeOverrides!.Keys);

        // The spreadsheet is updated: the "n/a" becomes a number, so Qty now infers as a number.
        using (var file = new ClosedXML.Excel.XLWorkbook(workbook.Path))
        {
            file.Worksheet(1).Cell(4, 2).Value = 11;
            file.Save();
        }

        var reopened = new DataSourcesViewModel();
        reopened.LoadFrom(definitions);

        var qty = reopened.Sources[0].Columns.Single(c => c.Name == "Qty");
        Assert.Equal(ColumnType.Number, qty.InferredType);
        Assert.Equal(ColumnType.Number, qty.Type);
        Assert.False(qty.IsOverridden);
        var item = reopened.Sources[0].Columns.Single(c => c.Name == "Item");
        Assert.Equal(ColumnType.Number, item.Type);
        Assert.True(item.IsOverridden);
        Assert.Equal(["Item"], reopened.Sources[0].TypeOverrides.Keys);
    }

    [Fact]
    public void LoadFrom_AnOlderProjectSavingEveryColumnsType_KeepsOnlyTheOnesThatDifferAsOverrides()
    {
        using var workbook = QuantitiesWorkbook();
        var viewModel = new DataSourcesViewModel();

        viewModel.LoadFrom([
            new DataSourceDefinition
            {
                Name = "quantities",
                FilePath = workbook.Path,
                SheetName = "Sheet1",
                ColumnTypeOverrides = new Dictionary<string, ColumnType>
                {
                    ["Item"] = ColumnType.String, // matches what's inferred
                    ["Qty"] = ColumnType.Number, // differs from the inferred text
                },
            },
        ]);

        var entry = viewModel.Sources[0];
        Assert.Equal(["Qty"], entry.TypeOverrides.Keys);
        Assert.Equal(ColumnType.Number, entry.Columns.Single(c => c.Name == "Qty").Type);
        Assert.False(entry.Columns.Single(c => c.Name == "Item").IsOverridden);
    }

    [Fact]
    public void LoadFrom_AnUndefinedTypeOverride_IsIgnored_AndKeepsTheInferredType()
    {
        using var workbook = QuantitiesWorkbook();
        var viewModel = new DataSourcesViewModel();

        // e.g. a hand-edited project file with a number that isn't a ColumnType.
        viewModel.LoadFrom([
            new DataSourceDefinition
            {
                Name = "quantities",
                FilePath = workbook.Path,
                SheetName = "Sheet1",
                ColumnTypeOverrides = new Dictionary<string, ColumnType> { ["Qty"] = (ColumnType)99 },
            },
        ]);

        var entry = viewModel.Sources[0];
        var qty = entry.Columns.Single(c => c.Name == "Qty");
        Assert.Null(entry.LoadError);
        Assert.Empty(entry.TypeOverrides);
        Assert.Equal(ColumnType.String, qty.Type);
        Assert.False(qty.IsOverridden);
        Assert.Equal(ColumnType.String, qty.SelectedOption!.Type);
    }

    [Fact]
    public void SettingAColumnBackToItsInferredType_RemovesTheOverride()
    {
        using var workbook = QuantitiesWorkbook();
        var viewModel = new DataSourcesViewModel();
        viewModel.AddDataSource(workbook.Path);
        var qty = viewModel.Sources[0].Columns.Single(c => c.Name == "Qty");

        qty.Type = ColumnType.Number;
        Assert.True(viewModel.Sources[0].TypeOverrides.ContainsKey("Qty"));

        qty.Type = ColumnType.String;
        Assert.False(qty.IsOverridden);
        Assert.Empty(viewModel.Sources[0].TypeOverrides);
    }
}
