using Sheeter.Core.Actions;
using Sheeter.Core.Filtering;
using Sheeter.Core.Joining;
using Sheeter.Core.Model;
using Sheeter.Core.Projects;
using Sheeter.Core.Tests.TestSupport;
using Xunit;

namespace Sheeter.Core.Tests.Projects;

public class ProjectSerializerTests
{
    private static SheeterProject MakeProject() => new()
    {
        DataSources =
        [
            new DataSourceDefinition
            {
                Name = "Customers",
                FilePath = "customers.xlsx",
                SheetName = "Sheet1",
                ColumnTypeOverrides = new Dictionary<string, ColumnType> { ["Id"] = ColumnType.Number },
            },
            new DataSourceDefinition { Name = "Orders", FilePath = "orders.xlsx", SheetName = "Sheet1" },
            new DataSourceDefinition { Name = "Regions", FilePath = "regions.xlsx", SheetName = "Sheet1" },
        ],
        Join = new JoinNodeDefinition
        {
            Left = new NestedJoinSourceDefinition
            {
                Node = new JoinNodeDefinition
                {
                    Left = new DataSourceRefJoinSourceDefinition { SourceName = "Customers" },
                    Right = new DataSourceRefJoinSourceDefinition { SourceName = "Regions" },
                    LeftKeyField = "Customers.RegionId",
                    RightKeyField = "Regions.Id",
                    JoinType = JoinType.Left,
                },
            },
            Right = new DataSourceRefJoinSourceDefinition { SourceName = "Orders" },
            LeftKeyField = "Customers.Id",
            RightKeyField = "Orders.CustomerId",
            JoinType = JoinType.Inner,
            DuplicateKeyMode = DuplicateKeyMode.Error,
        },
        Filter = new FilterGroup
        {
            Combinator = LogicalOperator.And,
            Conditions = [new FilterCondition { Field = "Orders.Status", Operator = FilterOperator.NotEmpty }],
            Groups =
            [
                new FilterGroup
                {
                    Combinator = LogicalOperator.Or,
                    Conditions =
                    [
                        new FilterCondition { Field = "Orders.Total", Operator = FilterOperator.GreaterThan, Value = "100" },
                        new FilterCondition { Field = "Orders.Rush", Operator = FilterOperator.Equals, Value = "true" },
                    ],
                },
            ],
        },
        Actions =
        [
            new ActionEntry
            {
                TypeId = FakeMergeAction.RegisteredTypeId,
                Config = new FakeActionConfig { Greeting = "Hello {{ name }}" },
            },
        ],
    };

    [Fact]
    public void RoundTrip_PreservesDataSourcesJoinFilterAndActions()
    {
        var registry = FakeMergeAction.CreateRegistry();
        var project = MakeProject();

        var json = ProjectSerializer.Serialize(project, registry);
        var restored = ProjectSerializer.Deserialize(json, registry);

        Assert.Equal(3, restored.DataSources.Count);
        Assert.Equal(ColumnType.Number, restored.DataSources[0].ColumnTypeOverrides!["Id"]);
        Assert.Null(restored.DataSources[1].ColumnTypeOverrides);

        Assert.NotNull(restored.Join);
        Assert.Equal(JoinType.Inner, restored.Join!.JoinType);
        Assert.Equal(DuplicateKeyMode.Error, restored.Join.DuplicateKeyMode);
        var nestedLeft = Assert.IsType<NestedJoinSourceDefinition>(restored.Join.Left);
        Assert.Equal(JoinType.Left, nestedLeft.Node.JoinType);
        var innerLeftSource = Assert.IsType<DataSourceRefJoinSourceDefinition>(nestedLeft.Node.Left);
        Assert.Equal("Customers", innerLeftSource.SourceName);
        var rightSource = Assert.IsType<DataSourceRefJoinSourceDefinition>(restored.Join.Right);
        Assert.Equal("Orders", rightSource.SourceName);

        Assert.NotNull(restored.Filter);
        Assert.Single(restored.Filter!.Conditions);
        Assert.Single(restored.Filter.Groups);
        Assert.Equal(LogicalOperator.Or, restored.Filter.Groups[0].Combinator);
        Assert.Equal(2, restored.Filter.Groups[0].Conditions.Count);

        var actionEntry = Assert.Single(restored.Actions);
        Assert.Equal(FakeMergeAction.RegisteredTypeId, actionEntry.TypeId);
        var config = Assert.IsType<FakeActionConfig>(actionEntry.Config);
        Assert.Equal("Hello {{ name }}", config.Greeting);

        var action = registry.CreateAction(actionEntry);
        Assert.IsType<FakeMergeAction>(action);
    }

    [Fact]
    public void Deserialize_AJoinSavedBeforeDuplicateKeyModeExisted_DefaultsToRowMultiplication()
    {
        var registry = FakeMergeAction.CreateRegistry();
        var json = System.Text.Json.Nodes.JsonNode.Parse(ProjectSerializer.Serialize(MakeProject(), registry))!;
        var join = json["join"]!.AsObject();
        var nested = join["left"]!["node"]!.AsObject();
        Assert.True(join.Remove("duplicateKeyMode"));
        Assert.True(nested.Remove("duplicateKeyMode"));

        var restored = ProjectSerializer.Deserialize(json.ToJsonString(), registry);

        Assert.Equal(DuplicateKeyMode.RowMultiplication, restored.Join!.DuplicateKeyMode);
        var nestedRestored = Assert.IsType<NestedJoinSourceDefinition>(restored.Join.Left);
        Assert.Equal(DuplicateKeyMode.RowMultiplication, nestedRestored.Node.DuplicateKeyMode);
    }

    [Fact]
    public void Serialize_UsesCamelCasePropertyNames()
    {
        var registry = FakeMergeAction.CreateRegistry();
        var project = MakeProject();

        var json = ProjectSerializer.Serialize(project, registry);

        Assert.Contains("\"dataSources\"", json);
        Assert.Contains("\"leftKeyField\"", json);
        Assert.Contains("\"typeId\"", json);
        Assert.Contains("\"greeting\"", json);
    }

    [Fact]
    public void Deserialize_UnknownActionTypeId_ThrowsProjectException()
    {
        var registry = new ActionRegistry();
        const string json = """
        {
          "dataSources": [],
          "actions": [ { "typeId": "does.not.exist", "config": {} } ]
        }
        """;

        Assert.Throws<ProjectException>(() => ProjectSerializer.Deserialize(json, registry));
    }

    [Fact]
    public void Deserialize_MalformedJson_ThrowsProjectException()
    {
        var registry = new ActionRegistry();

        Assert.Throws<ProjectException>(() => ProjectSerializer.Deserialize("{ not json", registry));
    }
}
