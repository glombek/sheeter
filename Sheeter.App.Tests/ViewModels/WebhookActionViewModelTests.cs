using System.Net.Http;
using System.Text.Json.Nodes;
using Sheeter.App.Tests.TestSupport;
using Sheeter.App.ViewModels;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Webhook;
using Xunit;

namespace Sheeter.App.Tests.ViewModels;

public class WebhookActionViewModelTests
{
    private static ActionRegistry Registry(RecordingHttpMessageHandler handler)
    {
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = WebhookMergeAction.RegisteredTypeId,
            ConfigType = typeof(WebhookActionConfig),
            CreateAction = config => new WebhookMergeAction((WebhookActionConfig)config, new HttpClient(handler)),
        });
        return registry;
    }

    /// <summary>One loaded spreadsheet with two rows, filtered (to everything) so the editor has
    /// rows to preview and send.</summary>
    private static (WebhookActionViewModel webhook, FilterViewModel filter, WorkbookFile customers) CreateWithRows(RecordingHttpMessageHandler handler)
    {
        var customers = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Name";
            sheet.Cell(1, 2).Value = "Total";
            sheet.Cell(2, 1).Value = "Alice";
            sheet.Cell(2, 2).Value = 10;
            sheet.Cell(3, 1).Value = "Bob";
            sheet.Cell(3, 2).Value = 20;
        });

        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(customers.Path);
        var join = new JoinViewModel(dataSources);
        var filter = new FilterViewModel(join);
        filter.ApplyFilterCommand.Execute(null);

        return (new WebhookActionViewModel(filter, Registry(handler)), filter, customers);
    }

    private static WebhookActionViewModel CreateWithoutRows(RecordingHttpMessageHandler handler) =>
        new(new FilterViewModel(new JoinViewModel(new DataSourcesViewModel())), Registry(handler));

    [Fact]
    public void BuildEntry_ThenLoadFrom_RoundTripsEveryField()
    {
        var source = CreateWithoutRows(new RecordingHttpMessageHandler());
        source.Url = " https://example.com/hook ";
        source.Method = "PATCH";
        source.AddHeaderCommand.Execute(null);
        source.Headers[0].Name = "Authorization";
        source.Headers[0].Value = "Bearer abc";
        source.AddHeaderCommand.Execute(null); // left blank, so it isn't saved
        source.BodyTemplate = "{ \"name\": {{ Name | object.to_json }} }";
        source.Scope = ActionScope.Batch;
        source.BatchWrapperProperty = "rows";

        var entry = source.BuildEntry();
        var config = Assert.IsType<WebhookActionConfig>(entry.Config);
        Assert.Equal(WebhookMergeAction.RegisteredTypeId, entry.TypeId);
        Assert.Equal("https://example.com/hook", config.Url);
        Assert.Single(config.Headers);

        var loaded = CreateWithoutRows(new RecordingHttpMessageHandler());
        loaded.LoadFrom(entry);

        Assert.Equal("https://example.com/hook", loaded.Url);
        Assert.Equal("PATCH", loaded.Method);
        var header = Assert.Single(loaded.Headers);
        Assert.Equal(("Authorization", "Bearer abc"), (header.Name, header.Value));
        Assert.Equal(source.BodyTemplate, loaded.BodyTemplate);
        Assert.Equal(ActionScope.Batch, loaded.Scope);
        Assert.True(loaded.IsBatch);
        Assert.Equal("rows", loaded.BatchWrapperProperty);
    }

    [Fact]
    public void LoadFrom_ALowercaseMethod_SelectsTheListedMethod()
    {
        var webhook = CreateWithoutRows(new RecordingHttpMessageHandler());

        webhook.LoadFrom(new ActionEntry
        {
            TypeId = WebhookMergeAction.RegisteredTypeId,
            Config = new WebhookActionConfig { Url = "https://example.com", Method = "put" },
        });

        Assert.Equal("PUT", webhook.Method);
    }

    [Fact]
    public void Preview_RendersTheRowJsonWithoutSending()
    {
        var handler = new RecordingHttpMessageHandler();
        var (webhook, _, customers) = CreateWithRows(handler);
        using (customers)
        {
            webhook.Url = "https://example.com/hook";
            webhook.BodyTemplate = "{ \"name\": {{ Name | object.to_json }} }";

            webhook.PreviewCommand.Execute(null);
            Assert.Null(webhook.PreviewError);
            Assert.Equal("Alice", JsonNode.Parse(webhook.RenderedPreview!)!["name"]!.GetValue<string>());
            Assert.Equal("Row 1 of 2", webhook.PreviewPositionLabel);

            webhook.PreviewNextRowCommand.Execute(null);
            Assert.Equal("Bob", JsonNode.Parse(webhook.RenderedPreview!)!["name"]!.GetValue<string>());

            webhook.Scope = ActionScope.Batch;
            Assert.Equal(2, JsonNode.Parse(webhook.RenderedPreview!)!.AsArray().Count);

            Assert.Empty(handler.Bodies);
        }
    }

    [Fact]
    public void Preview_InvalidJson_ShowsAnError()
    {
        var (webhook, _, customers) = CreateWithRows(new RecordingHttpMessageHandler());
        using (customers)
        {
            webhook.BodyTemplate = "{ \"name\": {{ Name }} }";

            webhook.PreviewCommand.Execute(null);

            Assert.Contains("valid JSON", webhook.PreviewError);
        }
    }

    [Fact]
    public async Task RunAsync_InvalidUrl_ReturnsABatchFailureWithoutSending()
    {
        var handler = new RecordingHttpMessageHandler();
        var (webhook, filter, customers) = CreateWithRows(handler);
        using (customers)
        {
            var result = await webhook.RunAsync(filter.GetRowsForActions()!, CancellationToken.None);

            Assert.Null(Assert.Single(result.Failures).RowIndex);
            Assert.NotNull(webhook.Error);
            Assert.Empty(handler.Bodies);
        }
    }

    [Fact]
    public async Task SendCommand_PostsOneRequestPerRow()
    {
        var handler = new RecordingHttpMessageHandler();
        var (webhook, _, customers) = CreateWithRows(handler);
        using (customers)
        {
            webhook.Url = "https://example.com/hook";

            await webhook.SendCommand.ExecuteAsync(null);

            Assert.Equal(2, handler.Bodies.Count);
            Assert.Equal("2 request(s) sent, 0 failed", webhook.Summary);
            Assert.Null(webhook.Error);
        }
    }

    [Fact]
    public void InsertField_AddsTheFieldAsAJsonValue()
    {
        var webhook = CreateWithoutRows(new RecordingHttpMessageHandler());
        webhook.BodyTemplate = "{ \"name\": ";

        webhook.InsertFieldCommand.Execute("customers.Name");

        Assert.Equal("{ \"name\": {{ customers.Name | object.to_json }}", webhook.BodyTemplate);
    }

    [Fact]
    public void InsertField_ANameWithSpaces_InsertsAReferenceThatRenders()
    {
        var customers = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "First Name";
            sheet.Cell(2, 1).Value = "Alice";
        });
        using (customers)
        {
            var dataSources = new DataSourcesViewModel();
            dataSources.AddDataSource(customers.Path);
            var filter = new FilterViewModel(new JoinViewModel(dataSources));
            filter.ApplyFilterCommand.Execute(null);
            var webhook = new WebhookActionViewModel(filter, Registry(new RecordingHttpMessageHandler()));
            var field = Assert.Single(webhook.AvailableFields);

            webhook.BodyTemplate = "{ \"name\": ";
            webhook.InsertFieldCommand.Execute(field);
            webhook.BodyTemplate += " }";
            webhook.PreviewCommand.Execute(null);

            Assert.DoesNotContain(" Name", webhook.BodyTemplate);
            Assert.Null(webhook.PreviewError);
            Assert.Equal("Alice", JsonNode.Parse(webhook.RenderedPreview!)!["name"]!.GetValue<string>());
        }
    }

    [Fact]
    public void Preview_Batch_ReportsEveryFailingRowFromOneAndCountsOnlyTheRowsSent()
    {
        var (webhook, _, customers) = CreateWithRows(new RecordingHttpMessageHandler());
        using (customers)
        {
            // Every row's Name is text, so writing it bare is invalid JSON for both rows.
            webhook.BodyTemplate = "{ \"name\": {{ Name }} }";
            webhook.Scope = ActionScope.Batch;

            webhook.PreviewCommand.Execute(null);

            Assert.Contains("2 of 2 row(s)", webhook.PreviewError);
            Assert.Contains("Row 1:", webhook.PreviewError);
            Assert.Contains("Row 2:", webhook.PreviewError);
            Assert.DoesNotContain("Row 0:", webhook.PreviewError);
            Assert.Equal("0 of 2 rows", webhook.PreviewPositionLabel);

            webhook.BodyTemplate = "{ \"total\": {{ Total }} }";
            webhook.PreviewCommand.Execute(null);

            Assert.Null(webhook.PreviewError);
            Assert.Equal("All 2 rows", webhook.PreviewPositionLabel);
        }
    }

    [Fact]
    public void LoadFrom_NullsFromAHandEditedProject_AreReadAsEmpty()
    {
        var webhook = CreateWithoutRows(new RecordingHttpMessageHandler());

        webhook.LoadFrom(new ActionEntry
        {
            TypeId = WebhookMergeAction.RegisteredTypeId,
            Config = new WebhookActionConfig
            {
                Url = null!,
                Method = null!,
                BodyTemplate = null!,
                Headers = [null!, new WebhookHeader { Name = null!, Value = "v" }],
            },
        });

        Assert.Equal(string.Empty, webhook.Url);
        Assert.Equal("POST", webhook.Method);
        Assert.Equal(string.Empty, webhook.BodyTemplate);
        var header = Assert.Single(webhook.Headers);
        Assert.Equal((string.Empty, "v"), (header.Name, header.Value));

        webhook.LoadFrom(new ActionEntry
        {
            TypeId = WebhookMergeAction.RegisteredTypeId,
            Config = new WebhookActionConfig { Url = "https://example.com", Headers = null! },
        });
        Assert.Empty(webhook.Headers);
    }
}
