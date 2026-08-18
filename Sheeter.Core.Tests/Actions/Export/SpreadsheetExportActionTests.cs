using ClosedXML.Excel;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Export;
using Sheeter.Core.Model;
using Sheeter.Core.Projects;
using Sheeter.Core.Templating;
using Xunit;

namespace Sheeter.Core.Tests.Actions.Export;

public class SpreadsheetExportActionTests : IDisposable
{
    private readonly string _outputDirectory =
        Path.Combine(Path.GetTempPath(), "sheeter-export-tests-" + Guid.NewGuid());

    private string OutputPath(string fileName = "export.xlsx") => Path.Combine(_outputDirectory, fileName);

    public void Dispose()
    {
        if (Directory.Exists(_outputDirectory))
        {
            Directory.Delete(_outputDirectory, recursive: true);
        }
    }

    private ActionRunContext Context() => new()
    {
        TemplateRenderer = new ScribanTemplateRenderer(),
        OutputDirectory = _outputDirectory,
    };

    private static MergeResult SampleRows() => new(
        columns:
        [
            new ColumnInfo("Name", ColumnType.String),
            new ColumnInfo("Amount", ColumnType.Number),
            new ColumnInfo("Due", ColumnType.Date),
        ],
        rows:
        [
            new MergedRow(new Dictionary<string, object?>
            {
                ["Name"] = "Alice",
                ["Amount"] = 12.5d,
                ["Due"] = new DateTime(2026, 1, 2),
            }),
            new MergedRow(new Dictionary<string, object?>
            {
                ["Name"] = "Bob",
                ["Amount"] = 40d,
                ["Due"] = null,
            }),
        ]);

    [Fact]
    public async Task RunAsync_WritesHeaderAndAllRowsWithTypedCells()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
        });

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(2, result.SucceededCount);
        Assert.False(result.HasFailures);

        using var workbook = new XLWorkbook(OutputPath());
        var sheet = workbook.Worksheets.Single();

        Assert.Equal("Name", sheet.Cell(1, 1).GetString());
        Assert.Equal("Amount", sheet.Cell(1, 2).GetString());
        Assert.Equal("Due", sheet.Cell(1, 3).GetString());

        Assert.Equal("Alice", sheet.Cell(2, 1).GetString());
        Assert.Equal(XLDataType.Number, sheet.Cell(2, 2).DataType);
        Assert.Equal(12.5d, sheet.Cell(2, 2).GetDouble());
        Assert.Equal(new DateTime(2026, 1, 2), sheet.Cell(2, 3).GetDateTime());

        Assert.Equal("Bob", sheet.Cell(3, 1).GetString());
        Assert.True(sheet.Cell(3, 3).IsEmpty());
    }

    [Fact]
    public async Task RunAsync_HonoursConfiguredColumnSelectionAndOrder()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            Columns = [ExportColumn.Source("Amount"), ExportColumn.Source("Name")],
        });

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(2, result.SucceededCount);
        Assert.False(result.HasFailures);

        using var workbook = new XLWorkbook(OutputPath());
        var sheet = workbook.Worksheets.Single();

        Assert.Equal("Amount", sheet.Cell(1, 1).GetString());
        Assert.Equal("Name", sheet.Cell(1, 2).GetString());
        Assert.True(sheet.Cell(1, 3).IsEmpty());
        Assert.Equal(12.5d, sheet.Cell(2, 1).GetDouble());
        Assert.Equal("Alice", sheet.Cell(2, 2).GetString());
    }

    [Fact]
    public async Task RunAsync_WithoutHeaderRow_StartsAtTheFirstDataRow()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            Columns = [ExportColumn.Source("Name")],
            IncludeHeaderRow = false,
        });

        await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        using var workbook = new XLWorkbook(OutputPath());
        var sheet = workbook.Worksheets.Single();

        Assert.Equal("Alice", sheet.Cell(1, 1).GetString());
        Assert.Equal("Bob", sheet.Cell(2, 1).GetString());
    }

    [Fact]
    public async Task RunAsync_JoinedDottedColumnNames_AreWrittenAsLiteralHeaders()
    {
        // Merged join columns are qualified as "SourceName.ColumnName"; the '.' is part of the
        // name, not a path separator, on both the header row and the per-row field lookup.
        var rows = new MergeResult(
            columns:
            [
                new ColumnInfo("Customers.Name", ColumnType.String),
                new ColumnInfo("Orders.Total", ColumnType.Number),
            ],
            rows:
            [
                new MergedRow(new Dictionary<string, object?>
                {
                    ["Customers.Name"] = "Alice",
                    ["Orders.Total"] = 99d,
                }),
            ]);

        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            Columns = [ExportColumn.Source("Customers.Name"), ExportColumn.Source("Orders.Total")],
        });

        var result = await action.RunAsync(rows, Context(), CancellationToken.None);

        Assert.Equal(1, result.SucceededCount);
        Assert.False(result.HasFailures);

        using var workbook = new XLWorkbook(OutputPath());
        var sheet = workbook.Worksheets.Single();
        Assert.Equal("Customers.Name", sheet.Cell(1, 1).GetString());
        Assert.Equal("Orders.Total", sheet.Cell(1, 2).GetString());
        Assert.Equal("Alice", sheet.Cell(2, 1).GetString());
        Assert.Equal(99d, sheet.Cell(2, 2).GetDouble());
    }

    [Fact]
    public async Task RunAsync_ColumnMissingFromSchema_IsReportedAsABatchFailureAndSkipped()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            Columns = [ExportColumn.Source("Name"), ExportColumn.Source("Removed")],
        });

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(2, result.SucceededCount);
        var failure = Assert.Single(result.Failures);
        Assert.Null(failure.RowIndex);
        Assert.Contains("Removed", failure.Message);

        using var workbook = new XLWorkbook(OutputPath());
        var sheet = workbook.Worksheets.Single();
        Assert.Equal("Name", sheet.Cell(1, 1).GetString());
        Assert.True(sheet.Cell(1, 2).IsEmpty());
    }

    [Fact]
    public async Task RunAsync_CalculatedColumn_RendersPerRowAndInterleavesWithSourceColumns()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            Columns =
            [
                ExportColumn.Source("Name"),
                ExportColumn.Calculated("Greeting", "Dear {{ Name }}"),
                ExportColumn.Source("Amount"),
            ],
        });

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(2, result.SucceededCount);
        Assert.False(result.HasFailures);

        using var workbook = new XLWorkbook(OutputPath());
        var sheet = workbook.Worksheets.Single();

        Assert.Equal("Greeting", sheet.Cell(1, 2).GetString());
        Assert.Equal("Dear Alice", sheet.Cell(2, 2).GetString());
        Assert.Equal("Dear Bob", sheet.Cell(3, 2).GetString());
        Assert.Equal(12.5d, sheet.Cell(2, 3).GetDouble());
    }

    [Fact]
    public async Task RunAsync_CalculatedColumn_NumericResultLandsAsARealNumber()
    {
        // A Scriban template always renders to text; an arithmetic column would be useless in
        // Excel if it stayed text, so a numeric-looking result is written as a number.
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            Columns = [ExportColumn.Calculated("WithVat", "{{ Amount * 1.2 }}")],
        });

        await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        using var workbook = new XLWorkbook(OutputPath());
        var sheet = workbook.Worksheets.Single();

        Assert.Equal(XLDataType.Number, sheet.Cell(2, 1).DataType);
        Assert.Equal(15d, sheet.Cell(2, 1).GetDouble(), 5);
        Assert.Equal(48d, sheet.Cell(3, 1).GetDouble(), 5);
    }

    [Fact]
    public async Task RunAsync_CalculatedColumn_KeepAsText_LeavesALeadingZeroIntact()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            Columns =
            [
                ExportColumn.Calculated("Coerced", "007"),
                ExportColumn.Calculated("Literal", "007", keepAsText: true),
            ],
        });

        await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        using var workbook = new XLWorkbook(OutputPath());
        var sheet = workbook.Worksheets.Single();

        Assert.Equal(XLDataType.Number, sheet.Cell(2, 1).DataType);
        Assert.Equal(XLDataType.Text, sheet.Cell(2, 2).DataType);
        Assert.Equal("007", sheet.Cell(2, 2).GetString());
    }

    [Fact]
    public async Task RunAsync_CalculatedColumn_CanReferenceDottedJoinedFields()
    {
        var rows = new MergeResult(
            columns: [new ColumnInfo("Orders.Total", ColumnType.Number)],
            rows: [new MergedRow(new Dictionary<string, object?> { ["Orders.Total"] = 10d })]);

        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            Columns = [ExportColumn.Calculated("Doubled", "{{ Orders.Total * 2 }}")],
        });

        var result = await action.RunAsync(rows, Context(), CancellationToken.None);

        Assert.Equal(1, result.SucceededCount);
        Assert.False(result.HasFailures);

        using var workbook = new XLWorkbook(OutputPath());
        Assert.Equal(20d, workbook.Worksheets.Single().Cell(2, 1).GetDouble());
    }

    [Fact]
    public async Task RunAsync_CalculatedColumn_NeedsNoMatchingSchemaColumn()
    {
        // A calculated column's header is just a label — it must not be looked up in, or
        // rejected against, the merged schema the way a source column is.
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            Columns = [ExportColumn.Calculated("NotAField", "constant")],
        });

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(2, result.SucceededCount);
        Assert.False(result.HasFailures);
    }

    [Fact]
    public async Task RunAsync_CalculatedColumnWithAnUnparseableTemplate_FailsOnceNotPerRow()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            Columns = [ExportColumn.Calculated("Broken", "{{ if }}")],
        });

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(0, result.SucceededCount);
        var failure = Assert.Single(result.Failures);
        Assert.Null(failure.RowIndex);
        Assert.Contains("Broken", failure.Message);
        Assert.False(File.Exists(OutputPath()));
    }

    [Fact]
    public async Task RunAsync_CalculatedColumnFailingOnOneRow_SkipsThatRowWithoutAGapOrABlankCell()
    {
        var rows = new MergeResult(
            columns: [new ColumnInfo("Name", ColumnType.String), new ColumnInfo("Amount", ColumnType.Number)],
            rows:
            [
                new MergedRow(new Dictionary<string, object?> { ["Name"] = "Alice", ["Amount"] = 2d }),
                // A column that mostly holds numbers but has one text cell — exactly the
                // mixed-type case a spreadsheet lets through.
                new MergedRow(new Dictionary<string, object?> { ["Name"] = "Bob", ["Amount"] = "n/a" }),
                new MergedRow(new Dictionary<string, object?> { ["Name"] = "Cara", ["Amount"] = 4d }),
            ]);

        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            // Dividing by text throws at render time, for Bob's row only.
            Columns = [ExportColumn.Source("Name"), ExportColumn.Calculated("Half", "{{ 10 / Amount }}")],
        });

        var result = await action.RunAsync(rows, Context(), CancellationToken.None);

        Assert.Equal(2, result.SucceededCount);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(1, failure.RowIndex);

        using var workbook = new XLWorkbook(OutputPath());
        var sheet = workbook.Worksheets.Single();
        Assert.Equal("Alice", sheet.Cell(2, 1).GetString());
        Assert.Equal("Cara", sheet.Cell(3, 1).GetString());
        Assert.True(sheet.Cell(4, 1).IsEmpty());
    }

    [Fact]
    public void CalculatedColumns_RoundTripThroughProjectSerialization()
    {
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = SpreadsheetExportAction.RegisteredTypeId,
            ConfigType = typeof(SpreadsheetExportActionConfig),
            CreateAction = config => new SpreadsheetExportAction((SpreadsheetExportActionConfig)config),
        });

        var project = new SheeterProject
        {
            DataSources = [],
            Actions =
            [
                new ActionEntry
                {
                    TypeId = SpreadsheetExportAction.RegisteredTypeId,
                    Config = new SpreadsheetExportActionConfig
                    {
                        OutputFilePath = OutputPath(),
                        Columns =
                        [
                            ExportColumn.Source("Name"),
                            ExportColumn.Calculated("Ref", "{{ Name }}-007", keepAsText: true),
                        ],
                    },
                },
            ],
        };

        var json = ProjectSerializer.Serialize(project, registry);
        var config = Assert.IsType<SpreadsheetExportActionConfig>(
            ProjectSerializer.Deserialize(json, registry).Actions[0].Config);

        Assert.False(config.Columns[0].IsCalculated);
        Assert.Equal("Name", config.Columns[0].Name);
        Assert.True(config.Columns[1].IsCalculated);
        Assert.Equal("{{ Name }}-007", config.Columns[1].Template);
        Assert.True(config.Columns[1].KeepAsText);
    }

    [Fact]
    public async Task RunAsync_NoOutputPath_FailsWithoutWritingAnything()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig());

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(0, result.SucceededCount);
        Assert.True(result.HasFailures);
        Assert.Null(result.Failures[0].RowIndex);
        Assert.False(Directory.Exists(_outputDirectory));
    }

    [Fact]
    public async Task RunAsync_RelativeOutputPath_ResolvesAgainstTheRunContextDirectory()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = Path.Combine("nested", "export.xlsx"),
        });

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(2, result.SucceededCount);
        Assert.True(File.Exists(Path.Combine(_outputDirectory, "nested", "export.xlsx")));
    }

    [Fact]
    public async Task RunAsync_SanitizesAnIllegalSheetName()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
            SheetName = "Q1/Q2 [draft]",
        });

        await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        using var workbook = new XLWorkbook(OutputPath());
        Assert.Equal("Q1_Q2 _draft_", workbook.Worksheets.Single().Name);
    }

    [Fact]
    public async Task RunAsync_EmptyResultSet_StillWritesAHeaderOnlySheet()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath(),
        });

        var rows = new MergeResult(columns: [new ColumnInfo("Name", ColumnType.String)], rows: []);

        var result = await action.RunAsync(rows, Context(), CancellationToken.None);

        Assert.Equal(0, result.SucceededCount);
        Assert.False(result.HasFailures);

        using var workbook = new XLWorkbook(OutputPath());
        Assert.Equal("Name", workbook.Worksheets.Single().Cell(1, 1).GetString());
    }

    [Fact]
    public async Task RunAsync_OutputFileNameTemplate_IsRenderedAndDateStamped()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath("merged-{{ Today | date.to_string '%Y-%m-%d' }}.xlsx"),
        });

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(2, result.SucceededCount);
        Assert.False(result.HasFailures);
        Assert.True(File.Exists(OutputPath($"merged-{DateTime.Now:yyyy-MM-dd}.xlsx")));
    }

    [Fact]
    public async Task RunAsync_OutputFileNameTemplate_ExposesRowCountAndAddsAMissingExtension()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath("merged-{{ RowCount }}-rows"),
        });

        await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.True(File.Exists(OutputPath("merged-2-rows.xlsx")));
    }

    [Fact]
    public async Task RunAsync_OutputFileNameTemplate_SanitizesCharactersIllegalInAFileName()
    {
        // A rendered clock time contains colons, which are legal in a template but not in a name.
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath("merged-{{ Now | date.to_string '%H:%M' }}.xlsx"),
        });

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(2, result.SucceededCount);
        var written = Assert.Single(Directory.GetFiles(_outputDirectory, "*.xlsx"));
        Assert.Matches(@"^merged-\d{2}_\d{2}\.xlsx$", Path.GetFileName(written));
    }

    [Fact]
    public async Task RunAsync_OutputFileNameTemplate_TrailingDotsInTheStampDoNotEatTheExtension()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath("merged-{{ Today | date.to_string '%Y.%m.%d' }}"),
        });

        await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.True(File.Exists(OutputPath($"merged-{DateTime.Now:yyyy.MM.dd}.xlsx")));
    }

    [Fact]
    public async Task RunAsync_BrokenOutputFileNameTemplate_FailsTheRunWithoutWritingAnything()
    {
        var action = new SpreadsheetExportAction(new SpreadsheetExportActionConfig
        {
            OutputFilePath = OutputPath("merged-{{ if }}.xlsx"),
        });

        var result = await action.RunAsync(SampleRows(), Context(), CancellationToken.None);

        Assert.Equal(0, result.SucceededCount);
        var failure = Assert.Single(result.Failures);
        Assert.Null(failure.RowIndex);
        Assert.Contains("template", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(_outputDirectory));
    }

    [Fact]
    public void Registration_RoundTripsThroughActionRegistryAndProjectSerializer()
    {
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = SpreadsheetExportAction.RegisteredTypeId,
            ConfigType = typeof(SpreadsheetExportActionConfig),
            CreateAction = config => new SpreadsheetExportAction((SpreadsheetExportActionConfig)config),
        });

        var entry = new ActionEntry
        {
            TypeId = SpreadsheetExportAction.RegisteredTypeId,
            Config = new SpreadsheetExportActionConfig
            {
                OutputFilePath = OutputPath(),
                SheetName = "Merged",
                Columns = [ExportColumn.Source("Amount"), ExportColumn.Source("Name")],
                IncludeHeaderRow = false,
            },
        };

        var project = new SheeterProject { DataSources = [], Actions = [entry] };

        var json = ProjectSerializer.Serialize(project, registry);
        var roundTripped = ProjectSerializer.Deserialize(json, registry);

        var config = Assert.IsType<SpreadsheetExportActionConfig>(roundTripped.Actions[0].Config);
        Assert.Equal(OutputPath(), config.OutputFilePath);
        Assert.Equal("Merged", config.SheetName);
        Assert.Equal(["Amount", "Name"], config.Columns.Select(c => c.Name));
        Assert.All(config.Columns, c => Assert.False(c.IsCalculated));
        Assert.False(config.IncludeHeaderRow);

        Assert.IsType<SpreadsheetExportAction>(registry.CreateAction(roundTripped.Actions[0]));
    }

    [Fact]
    public void Deserialize_ConfigSavedBeforeTheOptionalFieldsExisted_StillLoadsWithDefaults()
    {
        // A .shtr written by a build that only knew about outputFilePath must keep working.
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = SpreadsheetExportAction.RegisteredTypeId,
            ConfigType = typeof(SpreadsheetExportActionConfig),
            CreateAction = config => new SpreadsheetExportAction((SpreadsheetExportActionConfig)config),
        });

        var json = """
            {
              "dataSources": [],
              "actions": [
                { "typeId": "export.xlsx", "config": { "outputFilePath": "C:\\out\\merged.xlsx" } }
              ]
            }
            """;

        var project = ProjectSerializer.Deserialize(json, registry);

        var config = Assert.IsType<SpreadsheetExportActionConfig>(project.Actions[0].Config);
        Assert.Equal("C:\\out\\merged.xlsx", config.OutputFilePath);
        Assert.Equal("Sheet1", config.SheetName);
        Assert.Empty(config.Columns);
        Assert.True(config.IncludeHeaderRow);
    }
}
