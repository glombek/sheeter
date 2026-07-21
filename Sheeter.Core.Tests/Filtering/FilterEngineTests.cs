using Sheeter.Core.Filtering;
using Sheeter.Core.Model;
using Xunit;

namespace Sheeter.Core.Tests.Filtering;

public class FilterEngineTests
{
    private static MergeResult SampleResult()
    {
        var columns = new List<ColumnInfo>
        {
            new("Name", ColumnType.String),
            new("Age", ColumnType.Number),
            new("SignupDate", ColumnType.Date),
            new("Active", ColumnType.Boolean),
        };

        var rows = new List<MergedRow>
        {
            new(new Dictionary<string, object?> { ["Name"] = "Alice", ["Age"] = 30.0, ["SignupDate"] = new DateTime(2024, 1, 10), ["Active"] = true }),
            new(new Dictionary<string, object?> { ["Name"] = "Bob", ["Age"] = 25.0, ["SignupDate"] = new DateTime(2024, 3, 5), ["Active"] = false }),
            new(new Dictionary<string, object?> { ["Name"] = "Carol", ["Age"] = null, ["SignupDate"] = null, ["Active"] = null }),
        };

        return new MergeResult(columns, rows);
    }

    private static FilterGroup Single(FilterCondition condition) => new()
    {
        Combinator = LogicalOperator.And,
        Conditions = [condition],
    };

    [Fact]
    public void Equals_StringField_IsCaseInsensitive()
    {
        var result = FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "Name", Operator = FilterOperator.Equals, Value = "alice" }));
        Assert.Single(result.Rows);
        Assert.Equal("Alice", result.Rows[0]["Name"]);
    }

    [Fact]
    public void NotEquals_ExcludesMatchingRow()
    {
        var result = FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "Name", Operator = FilterOperator.NotEquals, Value = "Alice" }));
        Assert.Equal(2, result.Rows.Count);
    }

    [Fact]
    public void Empty_MatchesNullValues()
    {
        var result = FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "Age", Operator = FilterOperator.Empty }));
        Assert.Single(result.Rows);
        Assert.Equal("Carol", result.Rows[0]["Name"]);
    }

    [Fact]
    public void NotEmpty_ExcludesNullValues()
    {
        var result = FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "Age", Operator = FilterOperator.NotEmpty }));
        Assert.Equal(2, result.Rows.Count);
    }

    [Fact]
    public void GreaterThan_NumericComparison()
    {
        var result = FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "Age", Operator = FilterOperator.GreaterThan, Value = "26" }));
        Assert.Single(result.Rows);
        Assert.Equal("Alice", result.Rows[0]["Name"]);
    }

    [Fact]
    public void LessThan_NumericComparison()
    {
        var result = FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "Age", Operator = FilterOperator.LessThan, Value = "26" }));
        Assert.Single(result.Rows);
        Assert.Equal("Bob", result.Rows[0]["Name"]);
    }

    [Fact]
    public void Contains_IsCaseInsensitiveSubstringMatch()
    {
        var result = FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "Name", Operator = FilterOperator.Contains, Value = "ARO" }));
        Assert.Single(result.Rows);
        Assert.Equal("Carol", result.Rows[0]["Name"]);
    }

    [Fact]
    public void DateBefore_ComparesDateOnly()
    {
        var result = FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "SignupDate", Operator = FilterOperator.DateBefore, Value = "2024-02-01" }));
        Assert.Single(result.Rows);
        Assert.Equal("Alice", result.Rows[0]["Name"]);
    }

    [Fact]
    public void DateAfter_ComparesDateOnly()
    {
        var result = FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "SignupDate", Operator = FilterOperator.DateAfter, Value = "2024-02-01" }));
        Assert.Single(result.Rows);
        Assert.Equal("Bob", result.Rows[0]["Name"]);
    }

    [Fact]
    public void DateEquals_MatchesExactDay()
    {
        var result = FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "SignupDate", Operator = FilterOperator.DateEquals, Value = "2024-01-10" }));
        Assert.Single(result.Rows);
        Assert.Equal("Alice", result.Rows[0]["Name"]);
    }

    [Fact]
    public void DateOperator_OnNonDateColumn_Throws()
    {
        Assert.Throws<FilterException>(() =>
            FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "Name", Operator = FilterOperator.DateBefore, Value = "2024-01-01" })));
    }

    [Fact]
    public void UnknownField_Throws()
    {
        Assert.Throws<FilterException>(() =>
            FilterEngine.Apply(SampleResult(), Single(new FilterCondition { Field = "DoesNotExist", Operator = FilterOperator.Equals, Value = "x" })));
    }

    [Fact]
    public void NestedGroups_OrCombinator_MatchesEither()
    {
        var group = new FilterGroup
        {
            Combinator = LogicalOperator.Or,
            Conditions =
            [
                new FilterCondition { Field = "Name", Operator = FilterOperator.Equals, Value = "Alice" },
                new FilterCondition { Field = "Name", Operator = FilterOperator.Equals, Value = "Bob" },
            ],
        };

        var result = FilterEngine.Apply(SampleResult(), group);
        Assert.Equal(2, result.Rows.Count);
    }

    [Fact]
    public void NestedGroups_AndOfOr_CombinesCorrectly()
    {
        var outer = new FilterGroup
        {
            Combinator = LogicalOperator.And,
            Conditions = [new FilterCondition { Field = "Active", Operator = FilterOperator.Equals, Value = "true" }],
            Groups =
            [
                new FilterGroup
                {
                    Combinator = LogicalOperator.Or,
                    Conditions =
                    [
                        new FilterCondition { Field = "Age", Operator = FilterOperator.GreaterThan, Value = "100" },
                        new FilterCondition { Field = "Name", Operator = FilterOperator.Equals, Value = "Alice" },
                    ],
                },
            ],
        };

        var result = FilterEngine.Apply(SampleResult(), outer);
        Assert.Single(result.Rows);
        Assert.Equal("Alice", result.Rows[0]["Name"]);
    }
}
