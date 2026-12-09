using System.Net;
using System.Text.Json.Nodes;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Webhook;
using Sheeter.Core.Model;
using Sheeter.Core.Projects;
using Sheeter.Core.Templating;
using Sheeter.Core.Tests.TestSupport;
using Xunit;

namespace Sheeter.Core.Tests.Actions.Webhook;

public class WebhookMergeActionTests
{
    private readonly FakeHttpMessageHandler _handler = new();

    private WebhookMergeAction Action(WebhookActionConfig config) => new(config, new HttpClient(_handler));

    private static ActionRunContext Context() => new()
    {
        TemplateRenderer = new ScribanTemplateRenderer(),
        OutputDirectory = Path.GetTempPath(),
    };

    /// <summary>Two rows shaped like a real join: every field name is qualified "source.Column".</summary>
    private static MergeResult JoinedRows() => new(
        columns: [new ColumnInfo("customers.Name", ColumnType.String), new ColumnInfo("orders.Total", ColumnType.Number)],
        rows:
        [
            new MergedRow(new Dictionary<string, object?> { ["customers.Name"] = "Alice", ["orders.Total"] = 10.5 }),
            new MergedRow(new Dictionary<string, object?> { ["customers.Name"] = "Bob \"B\"", ["orders.Total"] = 20d }),
        ]);

    [Fact]
    public async Task PerRow_SendsOneRequestPerRowWithTheRenderedBody()
    {
        var action = Action(new WebhookActionConfig
        {
            Url = "https://example.com/hook",
            BodyTemplate = """{ "name": {{ customers.Name | object.to_json }}, "total": {{ orders.Total }} }""",
        });

        var result = await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Equal(2, result.SucceededCount);
        Assert.Empty(result.Failures);
        Assert.Equal(2, _handler.Requests.Count);
        Assert.All(_handler.Requests, r =>
        {
            Assert.Equal(HttpMethod.Post, r.Method);
            Assert.Equal("https://example.com/hook", r.Uri?.ToString());
            Assert.Equal("application/json", r.ContentType);
        });
        Assert.Equal("Alice", JsonNode.Parse(_handler.Requests[0].Body!)!["name"]!.GetValue<string>());
        Assert.Equal(10.5, JsonNode.Parse(_handler.Requests[0].Body!)!["total"]!.GetValue<double>());
        // to_json escapes the quotes in the value, so the body is still valid JSON.
        Assert.Equal("Bob \"B\"", JsonNode.Parse(_handler.Requests[1].Body!)!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task EmptyBodyTemplate_SendsTheRowWithLiteralDottedFieldNames()
    {
        var action = Action(new WebhookActionConfig { Url = "https://example.com/hook" });

        await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        var body = JsonNode.Parse(_handler.Requests[0].Body!)!.AsObject();
        Assert.Equal("Alice", body["customers.Name"]!.GetValue<string>());
        Assert.Equal(10.5, body["orders.Total"]!.GetValue<double>());
        Assert.False(body.ContainsKey("customers"));
    }

    [Fact]
    public async Task Batch_SendsOneRequestWithAnArrayOfRows()
    {
        var action = Action(new WebhookActionConfig
        {
            Url = "https://example.com/hook",
            Scope = ActionScope.Batch,
            BodyTemplate = """{ "name": {{ customers.Name | object.to_json }} }""",
        });

        var result = await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Equal(ActionScope.Batch, action.Scope);
        Assert.Equal(2, result.SucceededCount);
        var request = Assert.Single(_handler.Requests);
        var array = JsonNode.Parse(request.Body!)!.AsArray();
        Assert.Equal(["Alice", "Bob \"B\""], array.Select(n => n!["name"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Batch_WithAWrapperProperty_WrapsTheArrayInAnObject()
    {
        var action = Action(new WebhookActionConfig
        {
            Url = "https://example.com/hook",
            Scope = ActionScope.Batch,
            BatchWrapperProperty = "rows",
        });

        await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        var body = JsonNode.Parse(Assert.Single(_handler.Requests).Body!)!;
        Assert.Equal(2, body["rows"]!.AsArray().Count);
        Assert.Equal("Bob \"B\"", body["rows"]![1]!["customers.Name"]!.GetValue<string>());
    }

    [Fact]
    public async Task PerRow_AFailedRequestIsRecordedAndTheRestStillSend()
    {
        _handler.Respond = (_, index) => new HttpResponseMessage(index == 0 ? HttpStatusCode.InternalServerError : HttpStatusCode.OK);
        var action = Action(new WebhookActionConfig { Url = "https://example.com/hook" });

        var result = await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Equal(2, _handler.Requests.Count);
        Assert.Equal(1, result.SucceededCount);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(0, failure.RowIndex);
        Assert.Contains("500", failure.Message);
    }

    [Fact]
    public async Task PerRow_AnUnreachableServerIsRecordedPerRowNotThrown()
    {
        _handler.Respond = (_, _) => throw new HttpRequestException("Connection refused");
        var action = Action(new WebhookActionConfig { Url = "https://example.com/hook" });

        var result = await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Equal(0, result.SucceededCount);
        Assert.Equal([0, 1], result.Failures.Select(f => f.RowIndex));
        Assert.All(result.Failures, f => Assert.Contains("Connection refused", f.Message));
    }

    [Fact]
    public async Task PerRow_InvalidJsonFromTheTemplateFailsThatRowWithoutSending()
    {
        // Unquoted string values: valid Scriban, invalid JSON.
        var action = Action(new WebhookActionConfig { Url = "https://example.com/hook", BodyTemplate = """{ "name": {{ customers.Name }} }""" });

        var result = await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Empty(_handler.Requests);
        Assert.Equal(2, result.Failures.Count);
        Assert.All(result.Failures, f => Assert.Contains("valid JSON", f.Message));
    }

    [Fact]
    public async Task Batch_RowsThatFailToRenderAreLeftOutAndReported()
    {
        var action = Action(new WebhookActionConfig
        {
            Url = "https://example.com/hook",
            Scope = ActionScope.Batch,
            // Hand-quoted rather than to_json, so only Bob's quote breaks the JSON.
            BodyTemplate = """{ "name": "{{ customers.Name }}" }""",
        });

        var result = await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Equal(1, result.SucceededCount);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(1, failure.RowIndex);
        Assert.Single(JsonNode.Parse(Assert.Single(_handler.Requests).Body!)!.AsArray());
    }

    [Fact]
    public async Task Batch_AFailedRequestIsABatchLevelFailure()
    {
        _handler.Respond = (_, _) => new HttpResponseMessage(HttpStatusCode.BadRequest);
        var action = Action(new WebhookActionConfig { Url = "https://example.com/hook", Scope = ActionScope.Batch });

        var result = await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Equal(0, result.SucceededCount);
        var failure = Assert.Single(result.Failures);
        Assert.Null(failure.RowIndex);
        Assert.Contains("400", failure.Message);
    }

    [Fact]
    public async Task Batch_WithNoRows_SendsNothing()
    {
        var action = Action(new WebhookActionConfig { Url = "https://example.com/hook", Scope = ActionScope.Batch });

        var result = await action.RunAsync(new MergeResult([], []), Context(), CancellationToken.None);

        Assert.Empty(_handler.Requests);
        Assert.Equal(0, result.SucceededCount);
        Assert.Null(Assert.Single(result.Failures).RowIndex);
    }

    [Fact]
    public async Task MethodAndHeadersAreSent()
    {
        var action = Action(new WebhookActionConfig
        {
            Url = "https://example.com/hook",
            Method = "put",
            Headers =
            [
                new WebhookHeader { Name = "Authorization", Value = "Bearer abc" },
                new WebhookHeader { Name = "X-Source", Value = "sheeter" },
                new WebhookHeader { Name = "Content-Type", Value = "application/vnd.api+json" },
                new WebhookHeader(),
            ],
        });

        await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        var request = _handler.Requests[0];
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal("Bearer abc", request.Headers["Authorization"]);
        Assert.Equal("sheeter", request.Headers["X-Source"]);
        Assert.Equal("application/vnd.api+json", request.ContentType);
    }

    [Theory]
    [InlineData("", "POST", "URL")]
    [InlineData("example.com/hook", "POST", "URL")]
    [InlineData("ftp://example.com/hook", "POST", "URL")]
    [InlineData("https://example.com/hook", "GET", "method")]
    public async Task InvalidConfig_ReturnsABatchFailureAndSendsNothing(string url, string method, string expected)
    {
        var action = Action(new WebhookActionConfig { Url = url, Method = method });

        var result = await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Empty(_handler.Requests);
        var failure = Assert.Single(result.Failures);
        Assert.Null(failure.RowIndex);
        Assert.Contains(expected, failure.Message);
    }

    [Theory]
    [InlineData("X Api Key", "valid header name")]
    [InlineData("Authorization:", "valid header name")]
    [InlineData("Content-Length", "set automatically")]
    [InlineData("host", "set automatically")]
    public async Task InvalidHeaderName_ReturnsABatchFailureAndSendsNothing(string name, string expected)
    {
        var action = Action(new WebhookActionConfig
        {
            Url = "https://example.com/hook",
            Headers = [new WebhookHeader { Name = name, Value = "secret" }],
        });

        var result = await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Empty(_handler.Requests);
        var failure = Assert.Single(result.Failures);
        Assert.Null(failure.RowIndex);
        Assert.Contains(expected, failure.Message);
    }

    [Theory]
    [InlineData(ActionScope.PerRow)]
    [InlineData(ActionScope.Batch)]
    public async Task InvalidContentType_IsOneBatchFailureNotOnePerRow(ActionScope scope)
    {
        var action = Action(new WebhookActionConfig
        {
            Url = "https://example.com/hook",
            Scope = scope,
            Headers = [new WebhookHeader { Name = "Content-Type", Value = "not a media type" }],
        });

        var result = await action.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Empty(_handler.Requests);
        var failure = Assert.Single(result.Failures);
        Assert.Null(failure.RowIndex);
        Assert.Contains("Content-Type", failure.Message);
    }

    [Fact]
    public async Task NullHeadersFromAHandEditedProject_AreTreatedAsEmpty()
    {
        var noHeaders = Action(new WebhookActionConfig { Url = "https://example.com/hook", Headers = null! });
        var result = await noHeaders.RunAsync(JoinedRows(), Context(), CancellationToken.None);
        Assert.Empty(result.Failures);
        Assert.Equal(2, result.SucceededCount);

        _handler.Requests.Clear();
        var nullParts = Action(new WebhookActionConfig
        {
            Url = "https://example.com/hook",
            Headers =
            [
                null!,
                new WebhookHeader { Name = null!, Value = null! },
                new WebhookHeader { Name = "X-Empty", Value = null! },
            ],
        });
        result = await nullParts.RunAsync(JoinedRows(), Context(), CancellationToken.None);

        Assert.Empty(result.Failures);
        Assert.Equal(2, _handler.Requests.Count);
        Assert.Equal(string.Empty, _handler.Requests[0].Headers["X-Empty"]);
    }

    [Fact]
    public void Deserialize_NullHeaderFields_ValidatesWithoutThrowing()
    {
        var json = """
            { "dataSources": [], "actions": [ { "typeId": "webhook.post", "config": {
                "url": "https://example.com/hook", "method": null, "bodyTemplate": null,
                "headers": [ null, { "name": null, "value": null } ] } } ] }
            """;

        var config = Assert.IsType<WebhookActionConfig>(ProjectSerializer.Deserialize(json, Registry()).Actions[0].Config);

        Assert.Contains("method", WebhookMergeAction.Validate(config));
        Assert.Null(WebhookMergeAction.Validate(new WebhookActionConfig { Url = config.Url, Headers = config.Headers }));
    }

    [Fact]
    public async Task Cancellation_StopsTheRun()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var action = Action(new WebhookActionConfig { Url = "https://example.com/hook" });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => action.RunAsync(JoinedRows(), Context(), cts.Token));
        Assert.Empty(_handler.Requests);
    }

    private static ActionRegistry Registry()
    {
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = WebhookMergeAction.RegisteredTypeId,
            ConfigType = typeof(WebhookActionConfig),
            CreateAction = config => new WebhookMergeAction((WebhookActionConfig)config, new HttpClient(new FakeHttpMessageHandler())),
        });
        return registry;
    }

    [Fact]
    public void Registration_RoundTripsThroughActionRegistryAndProjectSerializer()
    {
        var registry = Registry();
        var entry = new ActionEntry
        {
            TypeId = WebhookMergeAction.RegisteredTypeId,
            Config = new WebhookActionConfig
            {
                Url = "https://example.com/hook",
                Method = "PATCH",
                Headers = [new WebhookHeader { Name = "X-Key", Value = "1" }],
                BodyTemplate = "{ \"a\": 1 }",
                Scope = ActionScope.Batch,
                BatchWrapperProperty = "rows",
            },
        };

        var json = ProjectSerializer.Serialize(new SheeterProject { DataSources = [], Actions = [entry] }, registry);
        var config = Assert.IsType<WebhookActionConfig>(ProjectSerializer.Deserialize(json, registry).Actions[0].Config);

        Assert.Equal("https://example.com/hook", config.Url);
        Assert.Equal("PATCH", config.Method);
        Assert.Equal(("X-Key", "1"), (config.Headers[0].Name, config.Headers[0].Value));
        Assert.Equal("{ \"a\": 1 }", config.BodyTemplate);
        Assert.Equal(ActionScope.Batch, config.Scope);
        Assert.Equal("rows", config.BatchWrapperProperty);
        Assert.IsType<WebhookMergeAction>(registry.CreateAction(new ActionEntry { TypeId = entry.TypeId, Config = config }));
    }

    [Fact]
    public void Deserialize_AConfigWithOnlyAUrl_LoadsWithDefaults()
    {
        var json = """
            { "dataSources": [], "actions": [ { "typeId": "webhook.post", "config": { "url": "https://example.com/hook" } } ] }
            """;

        var config = Assert.IsType<WebhookActionConfig>(ProjectSerializer.Deserialize(json, Registry()).Actions[0].Config);

        Assert.Equal("POST", config.Method);
        Assert.Empty(config.Headers);
        Assert.Equal(string.Empty, config.BodyTemplate);
        Assert.Equal(ActionScope.PerRow, config.Scope);
        Assert.Null(config.BatchWrapperProperty);
    }
}
