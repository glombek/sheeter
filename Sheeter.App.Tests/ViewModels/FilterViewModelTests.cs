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
            filter.AddConditionCommand.Execute(null);
            filter.Conditions[0].Field = "Status";
            filter.Conditions[0].Operator = FilterOperator.Equals;
            filter.Conditions[0].Value = "Shipped";
            filter.Combinator = LogicalOperator.Or;

            var group = filter.BuildFilterGroup();

            Assert.NotNull(group);
            Assert.Equal(LogicalOperator.Or, group!.Combinator);
            var condition = Assert.Single(group.Conditions);
            Assert.Equal("Status", condition.Field);
            Assert.Equal(FilterOperator.Equals, condition.Operator);
            Assert.Equal("Shipped", condition.Value);
        }
    }

    [Fact]
    public void LoadFrom_NullGroup_IsNoOp()
    {
        var (filter, workbook) = CreateWithOneLoadedSource();
        using (workbook)
        {
            filter.LoadFrom(null);

            Assert.Empty(filter.Conditions);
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

            var condition = Assert.Single(filter.Conditions);
            Assert.Equal("Status", condition.Field);
            Assert.Equal("Shipped", condition.Value);
            Assert.Equal(LogicalOperator.And, filter.Combinator);
            Assert.NotNull(filter.FilteredResult);
            Assert.Equal(2, filter.FilteredResult!.Rows.Count);
            Assert.Null(filter.Error);
        }
    }

    [Fact]
    public void LoadFrom_NestedGroups_LoadsTopLevelConditionsAndSetsNonFatalError()
    {
        var (filter, workbook) = CreateWithOneLoadedSource();
        using (workbook)
        {
            var group = new FilterGroup
            {
                Conditions = [new FilterCondition { Field = "Status", Operator = FilterOperator.Equals, Value = "Shipped" }],
                Groups = [new FilterGroup { Conditions = [new FilterCondition { Field = "Status", Operator = FilterOperator.NotEmpty }] }],
            };

            filter.LoadFrom(group);

            Assert.Single(filter.Conditions);
            Assert.NotNull(filter.FilteredResult);
            Assert.NotNull(filter.Error);
        }
    }
}
