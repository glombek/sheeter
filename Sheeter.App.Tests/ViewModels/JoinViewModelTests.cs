using Sheeter.App.Tests.TestSupport;
using Sheeter.App.ViewModels;
using Sheeter.Core.Joining;
using Sheeter.Core.Projects;
using Xunit;

namespace Sheeter.App.Tests.ViewModels;

public class JoinViewModelTests
{
    private static (DataSourcesViewModel dataSources, JoinViewModel join, WorkbookFile customers, WorkbookFile orders)
        CreateWithTwoLoadedSources()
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
            sheet.Cell(1, 2).Value = "Status";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "Shipped";
        });

        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(customers.Path);
        dataSources.Sources[0].Name = "customers";
        dataSources.AddDataSource(orders.Path);
        dataSources.Sources[1].Name = "orders";

        return (dataSources, new JoinViewModel(dataSources), customers, orders);
    }

    [Fact]
    public void BuildDefinition_ReturnsNull_WhenSourcesNotBothSelected()
    {
        var (_, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            Assert.Null(join.BuildDefinition());
        }
    }

    [Fact]
    public void BuildDefinition_QualifiesKeyFieldsWithSourceNames()
    {
        var (dataSources, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            join.LeftSource = dataSources.Sources[0];
            join.RightSource = dataSources.Sources[1];
            join.LeftKeyField = "Id";
            join.RightKeyField = "CustomerId";
            join.JoinType = JoinType.Inner;
            join.DuplicateKeyMode = DuplicateKeyMode.Error;

            var definition = join.BuildDefinition();

            Assert.NotNull(definition);
            var left = Assert.IsType<DataSourceRefJoinSourceDefinition>(definition!.Left);
            var right = Assert.IsType<DataSourceRefJoinSourceDefinition>(definition.Right);
            Assert.Equal("customers", left.SourceName);
            Assert.Equal("orders", right.SourceName);
            Assert.Equal("customers.Id", definition.LeftKeyField);
            Assert.Equal("orders.CustomerId", definition.RightKeyField);
            Assert.Equal(JoinType.Inner, definition.JoinType);
            Assert.Equal(DuplicateKeyMode.Error, definition.DuplicateKeyMode);
        }
    }

    [Fact]
    public void LoadFrom_ResolvesSourcesUnqualifiesKeyFieldsAndRunsThePreview()
    {
        var (dataSources, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            var definition = new JoinNodeDefinition
            {
                Left = new DataSourceRefJoinSourceDefinition { SourceName = "customers" },
                Right = new DataSourceRefJoinSourceDefinition { SourceName = "orders" },
                LeftKeyField = "customers.Id",
                RightKeyField = "orders.CustomerId",
                JoinType = JoinType.Inner,
                DuplicateKeyMode = DuplicateKeyMode.RowMultiplication,
            };

            join.LoadFrom(definition);

            Assert.Same(dataSources.Sources[0], join.LeftSource);
            Assert.Same(dataSources.Sources[1], join.RightSource);
            Assert.Equal("Id", join.LeftKeyField);
            Assert.Equal("CustomerId", join.RightKeyField);
            Assert.Null(join.Error);
            Assert.NotNull(join.Result);
            Assert.Equal(1, join.Stats!.MatchedRowCount);
        }
    }

    [Fact]
    public void LoadFrom_NullDefinition_IsNoOp()
    {
        var (_, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            join.LoadFrom(null);

            Assert.Null(join.LeftSource);
            Assert.Null(join.RightSource);
            Assert.Null(join.Error);
        }
    }

    [Fact]
    public void LoadFrom_NestedJoinTree_SetsErrorInsteadOfThrowing()
    {
        var (_, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            var nested = new JoinNodeDefinition
            {
                Left = new NestedJoinSourceDefinition
                {
                    Node = new JoinNodeDefinition
                    {
                        Left = new DataSourceRefJoinSourceDefinition { SourceName = "customers" },
                        Right = new DataSourceRefJoinSourceDefinition { SourceName = "orders" },
                        LeftKeyField = "customers.Id",
                        RightKeyField = "orders.CustomerId",
                        JoinType = JoinType.Inner,
                    },
                },
                Right = new DataSourceRefJoinSourceDefinition { SourceName = "orders" },
                LeftKeyField = "customers.Id",
                RightKeyField = "orders.CustomerId",
                JoinType = JoinType.Inner,
            };

            join.LoadFrom(nested);

            Assert.NotNull(join.Error);
            Assert.Null(join.LeftSource);
            Assert.Null(join.Result);
        }
    }

    [Fact]
    public void ReplaceFile_PreservesKeyFieldWhenReplacementStillHasTheColumn()
    {
        var (dataSources, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            join.LeftSource = dataSources.Sources[0];
            join.RightSource = dataSources.Sources[1];
            join.LeftKeyField = "Id";
            join.RightKeyField = "CustomerId";

            using var replacementCustomers = new WorkbookFile(sheet =>
            {
                sheet.Cell(1, 1).Value = "Id";
                sheet.Cell(1, 2).Value = "Email";
                sheet.Cell(2, 1).Value = 3;
                sheet.Cell(2, 2).Value = "carol@example.com";
            });

            dataSources.ReplaceFile(dataSources.Sources[0], replacementCustomers.Path);

            Assert.Equal("Id", join.LeftKeyField);
            Assert.Contains("Id", join.LeftAvailableColumns);
            Assert.Contains("Email", join.LeftAvailableColumns);
        }
    }

    [Fact]
    public void PreviewJoin_IsUnavailableUntilASecondSpreadsheetIsLoaded()
    {
        using var customers = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(2, 1).Value = 1;
        });
        using var orders = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "CustomerId";
            sheet.Cell(2, 1).Value = 1;
        });

        var dataSources = new DataSourcesViewModel();
        var join = new JoinViewModel(dataSources);

        Assert.False(join.RequiresJoin);
        Assert.False(join.PreviewJoinCommand.CanExecute(null));
        Assert.Contains("No spreadsheets are loaded", join.JoinUnavailableMessage);

        dataSources.AddDataSource(customers.Path);

        Assert.False(join.RequiresJoin);
        Assert.False(join.PreviewJoinCommand.CanExecute(null));
        Assert.Contains("nothing to join", join.JoinUnavailableMessage);

        dataSources.AddDataSource(orders.Path);

        Assert.True(join.RequiresJoin);
        Assert.True(join.PreviewJoinCommand.CanExecute(null));
        Assert.Null(join.JoinUnavailableMessage);
    }

    [Fact]
    public void ReplaceFile_ReRunsTheJoinAndTheFilterAgainstTheNewData()
    {
        var (dataSources, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            var filter = new FilterViewModel(join);
            join.LeftSource = dataSources.Sources[0];
            join.RightSource = dataSources.Sources[1];
            join.LeftKeyField = "Id";
            join.RightKeyField = "CustomerId";
            join.PreviewJoinCommand.Execute(null);
            filter.ApplyFilterCommand.Execute(null);

            // The fixture's orders workbook has one row, matching customer 1 only.
            Assert.Single(filter.FilteredResult!.Rows);

            using var replacementOrders = new WorkbookFile(sheet =>
            {
                sheet.Cell(1, 1).Value = "CustomerId";
                sheet.Cell(1, 2).Value = "Status";
                sheet.Cell(2, 1).Value = 1;
                sheet.Cell(2, 2).Value = "Shipped";
                sheet.Cell(3, 1).Value = 2;
                sheet.Cell(3, 2).Value = "Pending";
            });

            dataSources.ReplaceFile(dataSources.Sources[1], replacementOrders.Path);

            // No manual re-run of either stage: the replacement propagates on its own.
            Assert.Null(join.Error);
            Assert.Equal(2, join.Result!.Rows.Count);
            Assert.Equal(2, filter.FilteredResult!.Rows.Count);
        }
    }

    [Fact]
    public void ReplaceFile_DoesNotApplyAFilterThatWasNeverAppliedInTheFirstPlace()
    {
        var (dataSources, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            var filter = new FilterViewModel(join);
            join.LeftSource = dataSources.Sources[0];
            join.RightSource = dataSources.Sources[1];
            join.LeftKeyField = "Id";
            join.RightKeyField = "CustomerId";
            join.PreviewJoinCommand.Execute(null);

            using var replacement = new WorkbookFile(sheet =>
            {
                sheet.Cell(1, 1).Value = "CustomerId";
                sheet.Cell(1, 2).Value = "Status";
                sheet.Cell(2, 1).Value = 1;
                sheet.Cell(2, 2).Value = "Shipped";
            });

            dataSources.ReplaceFile(dataSources.Sources[1], replacement.Path);

            Assert.Null(filter.FilteredResult);
            // The field pickers still refresh, so the Filter tab isn't left offering stale columns.
            Assert.Contains("orders.Status", filter.AvailableFields);
        }
    }

    [Fact]
    public void ReplaceFile_ReplacementMissingTheKeyColumn_DropsTheStaleJoinResultAndSaysSo()
    {
        var (dataSources, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            var filter = new FilterViewModel(join);
            join.LeftSource = dataSources.Sources[0];
            join.RightSource = dataSources.Sources[1];
            join.LeftKeyField = "Id";
            join.RightKeyField = "CustomerId";
            join.PreviewJoinCommand.Execute(null);
            filter.ApplyFilterCommand.Execute(null);
            Assert.NotNull(join.Result);

            using var replacement = new WorkbookFile(sheet =>
            {
                sheet.Cell(1, 1).Value = "SomethingElse";
                sheet.Cell(2, 1).Value = "x";
            });

            dataSources.ReplaceFile(dataSources.Sources[1], replacement.Path);

            Assert.Null(join.RightKeyField);
            Assert.Null(join.Result);
            Assert.NotNull(join.Error);
            Assert.Null(filter.FilteredResult);
        }
    }

    [Fact]
    public void RemoveDataSource_DropsTheStaleJoinPreviewAndFallsBackToTheSingleSourcePassThrough()
    {
        var (dataSources, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            var filter = new FilterViewModel(join);
            join.LeftSource = dataSources.Sources[0];
            join.RightSource = dataSources.Sources[1];
            join.LeftKeyField = "Id";
            join.RightKeyField = "CustomerId";
            join.PreviewJoinCommand.Execute(null);
            filter.ApplyFilterCommand.Execute(null);

            dataSources.RemoveDataSourceCommand.Execute(dataSources.Sources[1]);

            // The join's own preview is stale and goes; with one source left the pass-through
            // takes over, so the filter re-applies over just the remaining customers rows.
            Assert.Null(join.Result);
            Assert.Null(join.PreviewTable);
            // Pass-through columns are the source's own, unqualified — only JoinEngine prefixes
            // them with the source name.
            Assert.Equal(2, filter.FilteredResult!.Rows.Count);
            Assert.Equal(["Id", "Name"], filter.FilteredResult.Columns.Select(c => c.Name));
        }
    }

    [Fact]
    public void ReplaceFile_SingleSource_ReAppliesTheFilterWithNoJoinInvolved()
    {
        using var workbook = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Name";
            sheet.Cell(2, 1).Value = "Alice";
        });

        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(workbook.Path);
        var join = new JoinViewModel(dataSources);
        var filter = new FilterViewModel(join);
        filter.ApplyFilterCommand.Execute(null);
        Assert.Single(filter.FilteredResult!.Rows);

        using var replacement = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Name";
            sheet.Cell(2, 1).Value = "Bob";
            sheet.Cell(3, 1).Value = "Cara";
        });

        dataSources.ReplaceFile(dataSources.Sources[0], replacement.Path);

        Assert.Null(join.Error);
        Assert.Equal(2, filter.FilteredResult!.Rows.Count);
    }

    [Fact]
    public void ReplaceFile_ClearsKeyFieldWhenReplacementNoLongerHasTheColumn()
    {
        var (dataSources, join, customers, orders) = CreateWithTwoLoadedSources();
        using (customers)
        using (orders)
        {
            join.LeftSource = dataSources.Sources[0];
            join.RightSource = dataSources.Sources[1];
            join.LeftKeyField = "Id";
            join.RightKeyField = "CustomerId";

            using var replacementCustomers = new WorkbookFile(sheet =>
            {
                sheet.Cell(1, 1).Value = "CustomerNumber";
                sheet.Cell(2, 1).Value = 3;
            });

            dataSources.ReplaceFile(dataSources.Sources[0], replacementCustomers.Path);

            Assert.Null(join.LeftKeyField);
            Assert.Equal(["CustomerNumber"], join.LeftAvailableColumns);
        }
    }

    [Fact]
    public void LoadFrom_SourceFailedToLoad_StillSelectsItByNameAndRecoversAfterReplaceFile()
    {
        using var orders = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "CustomerId";
            sheet.Cell(1, 2).Value = "Status";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "Shipped";
        });

        var dataSources = new DataSourcesViewModel();
        // "customers" fails to load (moved file) — the entry still exists with the right Name.
        dataSources.LoadFrom([
            new DataSourceDefinition { Name = "customers", FilePath = "C:\\moved.xlsx", SheetName = "Sheet1" },
        ]);
        dataSources.AddDataSource(orders.Path);
        dataSources.Sources[1].Name = "orders";
        var join = new JoinViewModel(dataSources);

        var definition = new JoinNodeDefinition
        {
            Left = new DataSourceRefJoinSourceDefinition { SourceName = "customers" },
            Right = new DataSourceRefJoinSourceDefinition { SourceName = "orders" },
            LeftKeyField = "customers.Id",
            RightKeyField = "orders.CustomerId",
            JoinType = JoinType.Inner,
        };

        join.LoadFrom(definition);

        // Selection is preserved by Name even though the source never loaded — this is what lets
        // the user fix it via "Replace..." without having to redo the rest of the join config.
        Assert.Same(dataSources.Sources[0], join.LeftSource);
        Assert.Equal("Id", join.LeftKeyField);
        Assert.NotNull(join.Error);
        Assert.Null(join.Result);

        using var customers = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(2, 1).Value = 1;
        });
        dataSources.ReplaceFile(dataSources.Sources[0], customers.Path);
        join.PreviewJoinCommand.Execute(null);

        Assert.Null(join.Error);
        Assert.NotNull(join.Result);
        Assert.Equal(1, join.Stats!.MatchedRowCount);
    }

    /// <summary>Alice (Id 1) has two orders on the right; Bob (Id 2) has one.</summary>
    private static (DataSourcesViewModel dataSources, JoinViewModel join, WorkbookFile customers, WorkbookFile orders)
        CreateWithDuplicateRightKey()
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
            sheet.Cell(1, 2).Value = "Item";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "Widget";
            sheet.Cell(3, 1).Value = 1;
            sheet.Cell(3, 2).Value = "Gadget";
            sheet.Cell(4, 1).Value = 2;
            sheet.Cell(4, 2).Value = "Gizmo";
        });

        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(customers.Path);
        dataSources.Sources[0].Name = "customers";
        dataSources.AddDataSource(orders.Path);
        dataSources.Sources[1].Name = "orders";

        var join = new JoinViewModel(dataSources)
        {
            LeftSource = dataSources.Sources[0],
            RightSource = dataSources.Sources[1],
            LeftKeyField = "Id",
            RightKeyField = "CustomerId",
        };
        return (dataSources, join, customers, orders);
    }

    [Fact]
    public void DuplicateKeyMode_RowMultiplication_RepeatsTheLeftRowPerMatchAndCountsTheDuplicate()
    {
        var (_, join, customers, orders) = CreateWithDuplicateRightKey();
        using (customers)
        using (orders)
        {
            join.DuplicateKeyMode = DuplicateKeyMode.RowMultiplication;
            join.PreviewJoinCommand.Execute(null);

            Assert.Null(join.Error);
            Assert.Equal(3, join.Result!.Rows.Count);
            Assert.Equal(1, join.Stats!.DuplicateRightKeyGroupCount);
        }
    }

    [Fact]
    public void DuplicateKeyMode_FirstMatch_UsesOnlyTheFirstRightRow()
    {
        var (_, join, customers, orders) = CreateWithDuplicateRightKey();
        using (customers)
        using (orders)
        {
            join.DuplicateKeyMode = DuplicateKeyMode.FirstMatch;
            join.PreviewJoinCommand.Execute(null);

            Assert.Null(join.Error);
            Assert.Equal(2, join.Result!.Rows.Count);
            Assert.Equal("Widget", join.Result.Rows.Single(r => Equals(r["customers.Name"], "Alice"))["orders.Item"]);
            Assert.Equal(1, join.Stats!.DuplicateRightKeyGroupCount);
        }
    }

    [Fact]
    public void DuplicateKeyMode_Error_StopsTheJoinWithAMessage()
    {
        var (_, join, customers, orders) = CreateWithDuplicateRightKey();
        using (customers)
        using (orders)
        {
            join.DuplicateKeyMode = DuplicateKeyMode.Error;
            join.PreviewJoinCommand.Execute(null);

            Assert.Contains("duplicate", join.Error, StringComparison.OrdinalIgnoreCase);
            Assert.Null(join.Stats);
        }
    }

    [Theory]
    [InlineData(DuplicateKeyMode.RowMultiplication)]
    [InlineData(DuplicateKeyMode.FirstMatch)]
    [InlineData(DuplicateKeyMode.Error)]
    public void DuplicateKeyMode_RoundTripsThroughBuildDefinitionAndLoadFrom(DuplicateKeyMode mode)
    {
        var (dataSources, join, customers, orders) = CreateWithDuplicateRightKey();
        using (customers)
        using (orders)
        {
            join.DuplicateKeyMode = mode;
            var definition = join.BuildDefinition();

            var reopened = new JoinViewModel(dataSources);
            reopened.LoadFrom(definition);

            Assert.Equal(mode, reopened.DuplicateKeyMode);
        }
    }

    [Fact]
    public void EveryDuplicateKeyMode_HasALabelAndHelpText()
    {
        var (_, join, customers, orders) = CreateWithDuplicateRightKey();
        using (customers)
        using (orders)
        {
            Assert.Equal(Enum.GetValues<DuplicateKeyMode>().OrderBy(m => m), join.DuplicateKeyModeOptions.Select(o => o.Mode).OrderBy(m => m));

            foreach (var mode in Enum.GetValues<DuplicateKeyMode>())
            {
                join.DuplicateKeyMode = mode;
                Assert.False(string.IsNullOrWhiteSpace(join.DuplicateKeyModeHelp));
            }
        }
    }
}
