using Sheeter.App.Tests.TestSupport;
using Sheeter.App.ViewModels;
using Sheeter.Core.Filtering;
using Xunit;

namespace Sheeter.App.Tests.ViewModels;

public class FilterViewModelTests
{
    private static (FilterViewModel filter, WorkbookFile workbook) CreateWithOneLoadedSource()
    {
        var workbook = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Status";
            sheet.Cell(2, 1).Value = "Shipped";
            sheet.Cell(3, 1).Value = "Pending";
            sheet.Cell(4, 1).Value = "Shipped";
        });

        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(workbook.Path);
        var join = new JoinViewModel(dataSources);

        return (new FilterViewModel(join), workbook);
    }

    [Fact]
    public void BuildFilterGroup_ReturnsNull_WhenNoConditionsConfigured()
    {
        var (filter, workbook) = CreateWithOneLoadedSource();
        using (workbook)
        {
            Assert.Null(filter.BuildFilterGroup());
        }
    }

    [Fact]
    public void BuildFilterGroup_CapturesCombinatorAndConditions()
    {
        var (filter, workbook) = CreateWithOneLoadedSource();
        using (workbook)
        {
            filter.RootGroup.AddConditionCommand.Execute(null);
            filter.RootGroup.Conditions[0].Field = "Status";
            filter.RootGroup.Conditions[0].Operator = FilterOperator.Equals;
            filter.RootGroup.Conditions[0].Value = "Shipped";
            filter.RootGroup.Combinator = LogicalOperator.Or;

            var group = filter.BuildFilterGroup();

            Assert.NotNull(group);
            Assert.Equal(LogicalOperator.Or, group!.Combinator);
            var condition = Assert.Single(group.Conditions);
            Assert.Equal("Status", condition.Field);
            Assert.Equal(FilterOperator.Equals, condition.Operator);
            Assert.Equal("Shipped", condition.Value);
            Assert.Empty(group.Groups);
        }
    }

    [Fact]
    public void BuildFilterGroup_CapturesNestedSubgroups()
    {
        var (filter, workbook) = CreateWithOneLoadedSource();
        using (workbook)
        {
            filter.RootGroup.AddConditionCommand.Execute(null);
            filter.RootGroup.Conditions[0].Field = "Status";
            filter.RootGroup.Conditions[0].Value = "Shipped";

            filter.RootGroup.AddSubgroupCommand.Execute(null);
            var subgroup = filter.RootGroup.Subgroups[0];
            subgroup.Combinator = LogicalOperator.Or;
            subgroup.AddConditionCommand.Execute(null);
            subgroup.Conditions[0].Field = "Status";
            subgroup.Conditions[0].Operator = FilterOperator.NotEmpty;

            var group = filter.BuildFilterGroup();

            Assert.NotNull(group);
            Assert.Single(group!.Conditions);
            var builtSubgroup = Assert.Single(group.Groups);
            Assert.Equal(LogicalOperator.Or, builtSubgroup.Combinator);
            Assert.Single(builtSubgroup.Conditions);
        }
    }

    [Fact]
    public void RootGroup_RemoveSelfCommand_CannotExecute_ButSubgroupCanRemoveItself()
    {
        var (filter, workbook) = CreateWithOneLoadedSource();
        using (workbook)
        {
            Assert.False(filter.RootGroup.RemoveSelfCommand.CanExecute(null));

            filter.RootGroup.AddSubgroupCommand.Execute(null);
            var subgroup = filter.RootGroup.Subgroups[0];

            Assert.True(subgroup.RemoveSelfCommand.CanExecute(null));
            subgroup.RemoveSelfCommand.Execute(null);

            Assert.Empty(filter.RootGroup.Subgroups);
        }
    }

    [Fact]
    public void LoadFrom_NullGroup_IsNoOp()
    {
        var (filter, workbook) = CreateWithOneLoadedSource();
        using (workbook)
        {
            filter.LoadFrom(null);

            Assert.Empty(filter.RootGroup.Conditions);
            Assert.Null(filter.Error);
            Assert.Null(filter.FilteredResult);
        }
    }

    [Fact]
    public void LoadFrom_RehydratesConditionsAndReappliesTheFilter()
    {
        var (filter, workbook) = CreateWithOneLoadedSource();
        using (workbook)
        {
            var group = new FilterGroup
            {
                Combinator = LogicalOperator.And,
                Conditions = [new FilterCondition { Field = "Status", Operator = FilterOperator.Equals, Value = "Shipped" }],
            };

            filter.LoadFrom(group);

            var condition = Assert.Single(filter.RootGroup.Conditions);
            Assert.Equal("Status", condition.Field);
            Assert.Equal("Shipped", condition.Value);
            Assert.Equal(LogicalOperator.And, filter.RootGroup.Combinator);
            Assert.NotNull(filter.FilteredResult);
            Assert.Equal(2, filter.FilteredResult!.Rows.Count);
            Assert.Null(filter.Error);
        }
    }

    [Fact]
    public void LoadFrom_NestedGroups_RehydratesTheWholeTreeAndReappliesTheFilter()
    {
        var (filter, workbook) = CreateWithOneLoadedSource();
        using (workbook)
        {
            var group = new FilterGroup
            {
                Combinator = LogicalOperator.Or,
                Conditions = [new FilterCondition { Field = "Status", Operator = FilterOperator.Equals, Value = "Shipped" }],
                Groups = [new FilterGroup { Conditions = [new FilterCondition { Field = "Status", Operator = FilterOperator.Equals, Value = "Pending" }] }],
            };

            filter.LoadFrom(group);

            Assert.Single(filter.RootGroup.Conditions);
            var subgroup = Assert.Single(filter.RootGroup.Subgroups);
            Assert.Single(subgroup.Conditions);
            Assert.Equal("Pending", subgroup.Conditions[0].Value);
            Assert.True(subgroup.RemoveSelfCommand.CanExecute(null));

            Assert.NotNull(filter.FilteredResult);
            Assert.Equal(3, filter.FilteredResult!.Rows.Count); // Shipped-or-Pending matches all three rows
            Assert.Null(filter.Error);
        }
    }
}
