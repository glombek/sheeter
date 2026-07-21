using MimeKit;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Email;
using Sheeter.Core.Model;
using Sheeter.Core.Projects;
using Sheeter.Core.Templating;
using Xunit;

namespace Sheeter.Core.Tests.Actions.Email;

public class EmailMergeActionTests : IDisposable
{
    private readonly string _outputDirectory =
        Path.Combine(Path.GetTempPath(), "sheeter-email-tests-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_outputDirectory))
        {
            Directory.Delete(_outputDirectory, recursive: true);
        }
    }

    private static MergeResult RowsFrom(params IReadOnlyDictionary<string, object?>[] rows) =>
        new(
            columns: [new ColumnInfo("Name", ColumnType.String), new ColumnInfo("Email", ColumnType.String)],
            rows: rows.Select(r => new MergedRow(r)).ToList());

    private ActionRunContext ContextFor(string outputDirectory) => new()
    {
        TemplateRenderer = new ScribanTemplateRenderer(),
        OutputDirectory = outputDirectory,
    };

    [Fact]
    public async Task RunAsync_RendersTemplatesAndWritesEmlPerRow()
    {
        var action = new EmailMergeAction(new EmailActionConfig
        {
            SubjectTemplate = "Hello {{ Name }}",
            BodyTemplate = "<p>Dear {{ Name }}, welcome.</p>",
            ToField = "Email",
            FromAddress = "sender@example.com",
            FromName = "Sheeter",
            OutputDirectory = _outputDirectory,
        });

        var result = RowsFrom(
            new Dictionary<string, object?> { ["Name"] = "Alice", ["Email"] = "alice@example.com" },
            new Dictionary<string, object?> { ["Name"] = "Bob", ["Email"] = "bob@example.com" });

        var runResult = await action.RunAsync(result, ContextFor(_outputDirectory), CancellationToken.None);

        Assert.Equal(2, runResult.SucceededCount);
        Assert.False(runResult.HasFailures);

        var emlFiles = Directory.GetFiles(_outputDirectory, "*.eml").OrderBy(f => f).ToList();
        Assert.Equal(2, emlFiles.Count);

        var message = MimeMessage.Load(emlFiles[0]);
        Assert.Equal("Hello Alice", message.Subject);
        Assert.Contains("Dear Alice, welcome.", message.HtmlBody);
        Assert.Equal("alice@example.com", ((MailboxAddress)message.To[0]).Address);
        Assert.Equal("sender@example.com", ((MailboxAddress)message.From[0]).Address);
        Assert.Equal("Sheeter", ((MailboxAddress)message.From[0]).Name);
    }

    [Fact]
    public async Task RunAsync_MarkdownBodyFormat_ConvertsRenderedMarkdownToHtml()
    {
        var action = new EmailMergeAction(new EmailActionConfig
        {
            SubjectTemplate = "Hello {{ Name }}",
            BodyTemplate = "# Hi {{ Name }}\n\nThis is **bold** and *italic*.",
            BodyFormat = EmailBodyFormat.Markdown,
            ToField = "Email",
            FromAddress = "sender@example.com",
            OutputDirectory = _outputDirectory,
        });

        var result = RowsFrom(
            new Dictionary<string, object?> { ["Name"] = "Alice", ["Email"] = "alice@example.com" });

        var runResult = await action.RunAsync(result, ContextFor(_outputDirectory), CancellationToken.None);

        Assert.Equal(1, runResult.SucceededCount);
        var message = MimeMessage.Load(Directory.GetFiles(_outputDirectory, "*.eml").Single());
        Assert.Contains("<h1>Hi Alice</h1>", message.HtmlBody);
        Assert.Contains("<strong>bold</strong>", message.HtmlBody);
        Assert.Contains("<em>italic</em>", message.HtmlBody);
    }

    [Fact]
    public async Task RunAsync_JoinedDottedFieldNames_RenderCorrectlyAndResolveRecipient()
    {
        // Merged join columns are qualified as "SourceName.ColumnName"; both the templates and
        // the To-field must be able to reference them by that exact qualified name.
        var action = new EmailMergeAction(new EmailActionConfig
        {
            SubjectTemplate = "Hi {{ Customers.Name }}",
            BodyTemplate = "<p>Order confirmed for {{ Orders.Email }}</p>",
            ToField = "Orders.Email",
            FromAddress = "sender@example.com",
            OutputDirectory = _outputDirectory,
        });

        var result = new MergeResult(
            columns:
            [
                new ColumnInfo("Customers.Name", ColumnType.String),
                new ColumnInfo("Orders.Email", ColumnType.String),
            ],
            rows:
            [
                new MergedRow(new Dictionary<string, object?>
                {
                    ["Customers.Name"] = "Alice",
                    ["Orders.Email"] = "alice@example.com",
                }),
            ]);

        var runResult = await action.RunAsync(result, ContextFor(_outputDirectory), CancellationToken.None);

        Assert.Equal(1, runResult.SucceededCount);
        Assert.False(runResult.HasFailures);

        var message = MimeMessage.Load(Directory.GetFiles(_outputDirectory, "*.eml").Single());
        Assert.Equal("Hi Alice", message.Subject);
        Assert.Contains("Order confirmed for alice@example.com", message.HtmlBody);
        Assert.Equal("alice@example.com", ((MailboxAddress)message.To[0]).Address);
    }

    [Fact]
    public async Task RunAsync_RowMissingToField_RecordsFailureWithoutAbortingBatch()
    {
        var action = new EmailMergeAction(new EmailActionConfig
        {
            SubjectTemplate = "Hello {{ Name }}",
            BodyTemplate = "<p>Hi</p>",
            ToField = "Email",
            FromAddress = "sender@example.com",
            OutputDirectory = _outputDirectory,
        });

        var result = RowsFrom(
            new Dictionary<string, object?> { ["Name"] = "NoEmail", ["Email"] = null },
            new Dictionary<string, object?> { ["Name"] = "Bob", ["Email"] = "bob@example.com" });

        var runResult = await action.RunAsync(result, ContextFor(_outputDirectory), CancellationToken.None);

        Assert.Equal(1, runResult.SucceededCount);
        Assert.True(runResult.HasFailures);
        Assert.Equal(0, runResult.Failures[0].RowIndex);

        Assert.Single(Directory.GetFiles(_outputDirectory, "*.eml"));
    }

    [Fact]
    public void Registration_RoundTripsThroughActionRegistryAndProjectSerializer()
    {
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            ConfigType = typeof(EmailActionConfig),
            CreateAction = config => new EmailMergeAction((EmailActionConfig)config),
        });

        var entry = new ActionEntry
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            Config = new EmailActionConfig
            {
                SubjectTemplate = "Hi {{ Name }}",
                BodyTemplate = "# Body",
                BodyFormat = EmailBodyFormat.Markdown,
                ToField = "Email",
                FromAddress = "sender@example.com",
                OutputDirectory = _outputDirectory,
            },
        };

        var project = new SheeterProject { DataSources = [], Actions = [entry] };

        var json = ProjectSerializer.Serialize(project, registry);
        var roundTripped = ProjectSerializer.Deserialize(json, registry);

        var config = Assert.IsType<EmailActionConfig>(roundTripped.Actions[0].Config);
        Assert.Equal("Hi {{ Name }}", config.SubjectTemplate);
        Assert.Equal("Email", config.ToField);
        Assert.Equal(EmailBodyFormat.Markdown, config.BodyFormat);

        var action = registry.CreateAction(roundTripped.Actions[0]);
        Assert.IsType<EmailMergeAction>(action);
    }
}
