using Sheeter.Core.DataSources;
using Sheeter.Core.Joining;
using Sheeter.Core.Model;
using Xunit;

namespace Sheeter.Core.Tests.Joining;

public class JoinEngineTests
{
    private static DataSource MakeDataSource(
        string name,
        (string ColumnName, ColumnType Type)[] columns,
        params Dictionary<string, object?>[] rows)
    {
        return new DataSource(
            name,
            filePath: $"{name}.xlsx",
            sheetName: "Sheet1",
            columns: columns.Select(c => new ColumnInfo(c.ColumnName, c.Type)).ToList(),
            rows: rows);
    }

    private static DataSource Customers() => MakeDataSource(
        "Customers",
        [("Id", ColumnType.Number), ("Name", ColumnType.String)],
        new Dictionary<string, object?> { ["Id"] = 1.0, ["Name"] = "Alice" },
        new Dictionary<string, object?> { ["Id"] = 2.0, ["Name"] = "Bob" },
        new Dictionary<string, object?> { ["Id"] = 3.0, ["Name"] = "Carol" });

    private static DataSource Orders() => MakeDataSource(
        "Orders",
        [("CustomerId", ColumnType.Number), ("Product", ColumnType.String)],
        new Dictionary<string, object?> { ["CustomerId"] = 1.0, ["Product"] = "Widget" },
        new Dictionary<string, object?> { ["CustomerId"] = 2.0, ["Product"] = "Gadget" },
        new Dictionary<string, object?> { ["CustomerId"] = 99.0, ["Product"] = "Orphan" });

    private static JoinNode Node(JoinType type, DuplicateKeyMode mode = DuplicateKeyMode.RowMultiplication) => new()
    {
        Left = JoinSource.From(Customers()),
        Right = JoinSource.From(Orders()),
        LeftKeyField = "Customers.Id",
        RightKeyField = "Orders.CustomerId",
        JoinType = type,
        DuplicateKeyMode = mode,
    };

    [Fact]
    public void InnerJoin_OnlyKeepsMatchedRows()
    {
        var result = JoinEngine.Execute(Node(JoinType.Inner));

        Assert.Equal(2, result.Result.Rows.Count);
        Assert.Equal(["Alice", "Bob"], result.Result.Rows.Select(r => r["Customers.Name"]));
        Assert.Equal(1, result.Stats.LeftUnmatchedRowCount); // Carol has no order
        Assert.Equal(1, result.Stats.RightUnmatchedRowCount); // Orphan order has no customer
        Assert.Equal(2, result.Stats.MatchedRowCount);
    }

    [Fact]
    public void LeftJoin_KeepsUnmatchedLeftRowsWithNullRightFields()
    {
        var result = JoinEngine.Execute(Node(JoinType.Left));

        Assert.Equal(3, result.Result.Rows.Count);
        var carolRow = result.Result.Rows.Single(r => (string?)r["Customers.Name"] == "Carol");
        Assert.Null(carolRow["Orders.Product"]);
    }

    [Fact]
    public void ColumnsAreQualifiedWithSourceName()
    {
        var result = JoinEngine.Execute(Node(JoinType.Inner));

        Assert.Contains(result.Result.Columns, c => c.Name == "Customers.Name");
        Assert.Contains(result.Result.Columns, c => c.Name == "Orders.Product");
    }

    [Fact]
    public void DuplicateRightKeys_RowMultiplication_ProducesCrossProduct()
    {
        var orders = MakeDataSource(
            "Orders",
            [("CustomerId", ColumnType.Number), ("Product", ColumnType.String)],
            new Dictionary<string, object?> { ["CustomerId"] = 1.0, ["Product"] = "Widget" },
            new Dictionary<string, object?> { ["CustomerId"] = 1.0, ["Product"] = "Widget2" });

        var node = new JoinNode
        {
            Left = JoinSource.From(Customers()),
            Right = JoinSource.From(orders),
            LeftKeyField = "Customers.Id",
            RightKeyField = "Orders.CustomerId",
            JoinType = JoinType.Inner,
            DuplicateKeyMode = DuplicateKeyMode.RowMultiplication,
        };

        var result = JoinEngine.Execute(node);

        Assert.Equal(2, result.Result.Rows.Count);
        Assert.Equal(1, result.Stats.DuplicateRightKeyGroupCount);
    }

    [Fact]
    public void DuplicateRightKeys_FirstMatch_KeepsOnlyFirstRow()
    {
        var orders = MakeDataSource(
            "Orders",
            [("CustomerId", ColumnType.Number), ("Product", ColumnType.String)],
            new Dictionary<string, object?> { ["CustomerId"] = 1.0, ["Product"] = "Widget" },
            new Dictionary<string, object?> { ["CustomerId"] = 1.0, ["Product"] = "Widget2" });

        var node = new JoinNode
        {
            Left = JoinSource.From(Customers()),
            Right = JoinSource.From(orders),
            LeftKeyField = "Customers.Id",
            RightKeyField = "Orders.CustomerId",
            JoinType = JoinType.Inner,
            DuplicateKeyMode = DuplicateKeyMode.FirstMatch,
        };

        var result = JoinEngine.Execute(node);

        Assert.Single(result.Result.Rows);
        Assert.Equal("Widget", result.Result.Rows[0]["Orders.Product"]);
    }

    [Fact]
    public void DuplicateRightKeys_Error_Throws()
    {
        var orders = MakeDataSource(
            "Orders",
            [("CustomerId", ColumnType.Number), ("Product", ColumnType.String)],
            new Dictionary<string, object?> { ["CustomerId"] = 1.0, ["Product"] = "Widget" },
            new Dictionary<string, object?> { ["CustomerId"] = 1.0, ["Product"] = "Widget2" });

        var node = new JoinNode
        {
            Left = JoinSource.From(Customers()),
            Right = JoinSource.From(orders),
            LeftKeyField = "Customers.Id",
            RightKeyField = "Orders.CustomerId",
            JoinType = JoinType.Inner,
            DuplicateKeyMode = DuplicateKeyMode.Error,
        };

        var ex = Assert.Throws<JoinException>(() => JoinEngine.Execute(node));
        // Worded in the Join tab's own terms, not the enum's.
        Assert.Contains("1 duplicate join key group(s)", ex.Message);
        Assert.Contains("'Stop with an error'", ex.Message);
        Assert.Contains("'One row per match'", ex.Message);
        Assert.Contains("'First match only'", ex.Message);
        Assert.DoesNotContain("DuplicateKeyMode", ex.Message);
    }

    [Fact]
    public void UnknownKeyField_Throws()
    {
        var node = new JoinNode
        {
            Left = JoinSource.From(Customers()),
            Right = JoinSource.From(Orders()),
            LeftKeyField = "Customers.DoesNotExist",
            RightKeyField = "Orders.CustomerId",
            JoinType = JoinType.Inner,
        };

        Assert.Throws<JoinException>(() => JoinEngine.Execute(node));
    }

    [Fact]
    public void ChainedJoin_MergesThreeSources()
    {
        var products = MakeDataSource(
            "Products",
            [("Name", ColumnType.String), ("Price", ColumnType.Number)],
            new Dictionary<string, object?> { ["Name"] = "Widget", ["Price"] = 9.99 },
            new Dictionary<string, object?> { ["Name"] = "Gadget", ["Price"] = 19.99 });

        var innerNode = Node(JoinType.Inner);
        var outerNode = new JoinNode
        {
            Left = JoinSource.From(innerNode),
            Right = JoinSource.From(products),
            LeftKeyField = "Orders.Product",
            RightKeyField = "Products.Name",
            JoinType = JoinType.Inner,
        };

        var result = JoinEngine.Execute(outerNode);

        Assert.Equal(2, result.Result.Rows.Count);
        Assert.Contains(result.Result.Columns, c => c.Name == "Products.Price");
        var widgetRow = result.Result.Rows.Single(r => (string?)r["Customers.Name"] == "Alice");
        Assert.Equal(9.99, widgetRow["Products.Price"]);
    }

    [Fact]
    public void NormalizesKeysAcrossNumericAndStringRepresentations()
    {
        var left = MakeDataSource(
            "Left",
            [("Key", ColumnType.String)],
            new Dictionary<string, object?> { ["Key"] = "42" });

        var right = MakeDataSource(
            "Right",
            [("Key", ColumnType.Number)],
            new Dictionary<string, object?> { ["Key"] = 42.0 });

        var node = new JoinNode
        {
            Left = JoinSource.From(left),
            Right = JoinSource.From(right),
            LeftKeyField = "Left.Key",
            RightKeyField = "Right.Key",
            JoinType = JoinType.Inner,
        };

        var result = JoinEngine.Execute(node);

        Assert.Single(result.Result.Rows);
    }
}
