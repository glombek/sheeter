using Sheeter.App.Tests.TestSupport;
using Sheeter.App.ViewModels;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Export;
using Xunit;

namespace Sheeter.App.Tests.ViewModels;

public class SpreadsheetExportActionViewModelTests
{
    private static ActionRegistry Registry()
    {
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = SpreadsheetExportAction.RegisteredTypeId,
            ConfigType = typeof(SpreadsheetExportActionConfig),
            CreateAction = config => new SpreadsheetExportAction((SpreadsheetExportActionConfig)config),
        });
        return registry;
    }

    /// <summary>Drives the real pipeline over two joined temp workbooks so the export editor sees
    /// a live merged schema — qualified "source.Column" names included — rather than an empty one.</summary>
    private static (SpreadsheetExportActionViewModel export, FilterViewModel filter, WorkbookFile customers, WorkbookFile orders)
        CreateWithJoinedSchema()
    {
        var customers = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(1, 2).Value = "Name";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "Alice";
            sheet.Cell(3, 1).Value = 2;
            sheet.Cell(3, 2).Value = "Bob";
        });
        var orders = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "CustomerId";
            sheet.Cell(1, 2).Value = "Total";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = 10;
            sheet.Cell(3, 1).Value = 2;
            sheet.Cell(3, 2).Value = 20;
        });

        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(customers.Path);
        dataSources.Sources[0].Name = "customers";
        dataSources.AddDataSource(orders.Path);
        dataSources.Sources[1].Name = "orders";

        var join = new JoinViewModel(dataSources);
        join.LeftSource = dataSources.Sources[0];
        join.RightSource = dataSources.Sources[1];
        join.LeftKeyField = "Id";
        join.RightKeyField = "CustomerId";
        join.PreviewJoinCommand.Execute(null);

        var filter = new FilterViewModel(join);
        filter.ApplyFilterCommand.Execute(null);

        return (new SpreadsheetExportActionViewModel(filter, Registry()), filter, customers, orders);
    }

    /// <summary>No data sources loaded, so no merged schema — the state the editor is in the
    /// moment it's added to the Actions tab.</summary>
    private static SpreadsheetExportActionViewModel CreateWithoutSchema()
    {
        var join = new JoinViewModel(new DataSourcesViewModel());
        return new SpreadsheetExportActionViewModel(new FilterViewModel(join), Registry());
    }

    [Fact]
    public void Columns_MirrorTheMergedSchema_AllSelectedByDefault()
    {
        var (export, filter, customers, orders) = CreateWithJoinedSchema();
        using (customers)
        using (orders)
        {
            Assert.NotEmpty(export.Columns);
            Assert.Equal(filter.AvailableFields, export.Columns.Select(c => c.Name));
            Assert.All(export.Columns, c => Assert.True(c.IsSelected));
            Assert.All(export.Columns, c => Assert.False(c.IsCalculated));
        }
    }

    [Fact]
    public void Columns_RefreshWhenTheUpstreamSchemaAppears()
    {
        // The editor is created before any filter has been applied — the same order the Actions
        // tab creates it in — so it only ever sees the schema via the relayed PropertyChanged.
        var customers = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Name";
            sheet.Cell(2, 1).Value = "Alice";
        });

        using (customers)
        {
            var dataSources = new DataSourcesViewModel();
            var join = new JoinViewModel(dataSources);
            var filter = new FilterViewModel(join);
            var export = new SpreadsheetExportActionViewModel(filter, Registry());

            Assert.Empty(export.Columns);

            dataSources.AddDataSource(customers.Path);
            filter.ApplyFilterCommand.Execute(null);

            Assert.Equal(["Name"], export.Columns.Select(c => c.Name));
        }
    }

    [Fact]
    public void BuildEntry_CapturesSelectionAndOrder()
    {
        var (export, _, customers, orders) = CreateWithJoinedSchema();
        using (customers)
        using (orders)
        {
            var excluded = export.Columns[0].Name;
            export.Columns[0].IsSelected = false;
            export.SelectedColumn = export.Columns[^1];
            export.MoveColumnUpCommand.Execute(null);

            var entry = export.BuildEntry();
            var config = Assert.IsType<SpreadsheetExportActionConfig>(entry.Config);

            Assert.Equal(SpreadsheetExportAction.RegisteredTypeId, entry.TypeId);
            Assert.DoesNotContain(excluded, config.Columns.Select(c => c.Name));
            Assert.Equal(
                export.Columns.Where(c => c.IsSelected).Select(c => c.Name),
                config.Columns.Select(c => c.Name));
        }
    }

    [Fact]
    public void AddCalculatedColumn_InsertsBelowTheSelectionAndBuildsAsAFormulaColumn()
    {
        var (export, _, customers, orders) = CreateWithJoinedSchema();
        using (customers)
        using (orders)
        {
            export.SelectedColumn = export.Columns[0];

            export.AddCalculatedColumnCommand.Execute(null);
            var added = export.Columns[1];
            added.Name = "Doubled";
            added.Template = "{{ orders.Total * 2 }}";

            Assert.True(added.IsCalculated);
            Assert.Same(added, export.SelectedColumn);
            Assert.Null(added.TemplateError);

            var config = Assert.IsType<SpreadsheetExportActionConfig>(export.BuildEntry().Config);
            Assert.True(config.Columns[1].IsCalculated);
            Assert.Equal("Doubled", config.Columns[1].Name);
            Assert.Equal("{{ orders.Total * 2 }}", config.Columns[1].Template);
        }
    }

    [Fact]
    public void AddCalculatedColumn_Twice_GivesEachAUniqueDefaultName()
    {
        var export = CreateWithoutSchema();

        export.AddCalculatedColumnCommand.Execute(null);
        export.AddCalculatedColumnCommand.Execute(null);

        Assert.Equal(2, export.Columns.Count);
        Assert.NotEqual(export.Columns[0].Name, export.Columns[1].Name);
    }

    [Fact]
    public void CalculatedColumn_ReportsATemplateSyntaxErrorAsItIsEdited()
    {
        var export = CreateWithoutSchema();
        export.AddCalculatedColumnCommand.Execute(null);
        var column = export.Columns[0];

        column.Template = "{{ if }}";
        Assert.NotNull(column.TemplateError);

        column.Template = "{{ Name }}";
        Assert.Null(column.TemplateError);
    }

    [Fact]
    public void RemoveCalculatedColumn_LeavesSourceColumnsAlone()
    {
        var (export, _, customers, orders) = CreateWithJoinedSchema();
        using (customers)
        using (orders)
        {
            var sourceColumn = export.Columns[0];
            export.AddCalculatedColumnCommand.Execute(null);
            var calculated = export.Columns.Single(c => c.IsCalculated);

            export.RemoveCalculatedColumnCommand.Execute(sourceColumn);
            Assert.Contains(sourceColumn, export.Columns);

            export.RemoveCalculatedColumnCommand.Execute(calculated);
            Assert.DoesNotContain(calculated, export.Columns);
        }
    }

    [Fact]
    public void LoadFrom_RestoresPathSheetOrderSelectionAndCalculatedColumns()
    {
        var (export, filter, customers, orders) = CreateWithJoinedSchema();
        using (customers)
        using (orders)
        {
            var fields = filter.AvailableFields;

            export.LoadFrom(new ActionEntry
            {
                TypeId = SpreadsheetExportAction.RegisteredTypeId,
                Config = new SpreadsheetExportActionConfig
                {
                    OutputFilePath = "C:\\out\\merged-{{ RowCount }}.xlsx",
                    SheetName = "Merged",
                    IncludeHeaderRow = false,
                    Columns =
                    [
                        ExportColumn.Source(fields[^1]),
                        ExportColumn.Calculated("Note", "{{ RowCount }}", keepAsText: true),
                    ],
                },
            });

            Assert.Equal("C:\\out\\merged-{{ RowCount }}.xlsx", export.OutputFilePath);
            Assert.Equal("Merged", export.SheetName);
            Assert.False(export.IncludeHeaderRow);

            Assert.Equal(fields[^1], export.Columns[0].Name);
            Assert.True(export.Columns[0].IsSelected);

            var calculated = export.Columns[1];
            Assert.True(calculated.IsCalculated);
            Assert.Equal("Note", calculated.Name);
            Assert.True(calculated.KeepAsText);

            // Fields absent from the saved list are still listed, just unticked.
            Assert.Equal(fields.Count + 1, export.Columns.Count);
            Assert.All(export.Columns.Skip(2), c => Assert.False(c.IsSelected));
        }
    }

    [Fact]
    public void LoadFrom_EmptySavedColumnList_MeansEverySourceColumnSelected()
    {
        var (export, filter, customers, orders) = CreateWithJoinedSchema();
        using (customers)
        using (orders)
        {
            export.LoadFrom(new ActionEntry
            {
                TypeId = SpreadsheetExportAction.RegisteredTypeId,
                Config = new SpreadsheetExportActionConfig { OutputFilePath = "C:\\out\\merged.xlsx" },
            });

            Assert.Equal(filter.AvailableFields, export.Columns.Select(c => c.Name));
            Assert.All(export.Columns, c => Assert.True(c.IsSelected));
        }
    }

    [Fact]
    public void BuildEntry_RoundTripsThroughLoadFrom()
    {
        var (export, _, customers, orders) = CreateWithJoinedSchema();
        var (reloaded, _, customers2, orders2) = CreateWithJoinedSchema();
        using (customers)
        using (orders)
        using (customers2)
        using (orders2)
        {
            export.OutputFilePath = "C:\\out\\merged-{{ Today | date.to_string '%Y-%m-%d' }}.xlsx";
            export.SheetName = "Results";
            export.Columns[0].IsSelected = false;
            export.SelectedColumn = export.Columns[1];
            export.AddCalculatedColumnCommand.Execute(null);
            export.Columns[2].Name = "Calc";
            export.Columns[2].Template = "{{ RowCount }}";

            reloaded.LoadFrom(export.BuildEntry());

            Assert.Equal(export.OutputFilePath, reloaded.OutputFilePath);
            Assert.Equal("Results", reloaded.SheetName);
            Assert.Equal(
                export.Columns.Where(c => c.IsSelected).Select(c => c.Name),
                reloaded.Columns.Where(c => c.IsSelected).Select(c => c.Name));
            Assert.Contains(reloaded.Columns, c => c is { IsCalculated: true, Name: "Calc" });
        }
    }

    [Fact]
    public void OutputFilePath_PreviewResolvesTheTemplateAndReportsSyntaxErrors()
    {
        var (export, _, customers, orders) = CreateWithJoinedSchema();
        using (customers)
        using (orders)
        {
            export.OutputFilePath = "C:\\out\\merged-{{ RowCount }}-rows.xlsx";

            Assert.Null(export.PreviewError);
            Assert.Equal("C:\\out\\merged-2-rows.xlsx", export.ResolvedOutputPathPreview);

            export.OutputFilePath = "C:\\out\\merged-{{ if }}.xlsx";

            Assert.NotNull(export.PreviewError);
            Assert.Null(export.ResolvedOutputPathPreview);
        }
    }

    [Fact]
    public void OutputFilePath_PreviewShowsTheSanitizedNameAndAddedExtension()
    {
        var export = CreateWithoutSchema();

        export.OutputFilePath = "C:\\out\\merged-{{ Now | date.to_string '%H:%M' }}";

        Assert.Null(export.PreviewError);
        Assert.NotNull(export.ResolvedOutputPathPreview);
        Assert.Matches(@"merged-\d{2}_\d{2}\.xlsx$", export.ResolvedOutputPathPreview);
    }
}
