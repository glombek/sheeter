using Sheeter.App.Tests.TestSupport;
using Sheeter.App.ViewModels;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Email;
using Xunit;

namespace Sheeter.App.Tests.ViewModels;

public class EmailActionViewModelTests
{
    private sealed class OtherActionConfig : ActionConfig
    {
    }

    private static (EmailActionViewModel emailAction, ActionRegistry registry) Create()
    {
        var dataSources = new DataSourcesViewModel();
        var join = new JoinViewModel(dataSources);
        var filter = new FilterViewModel(join);
        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            ConfigType = typeof(EmailActionConfig),
            CreateAction = config => new EmailMergeAction((EmailActionConfig)config),
        });

        return (new EmailActionViewModel(filter, registry), registry);
    }

    [Fact]
    public void BuildActionEntries_CapturesCurrentTabStateAsOneEmailEntry()
    {
        var (emailAction, _) = Create();
        emailAction.SubjectTemplate = "Hello {{ Name }}";
        emailAction.BodyTemplate = "<p>Hi {{ Name }}</p>";
        emailAction.BodyFormat = EmailBodyFormat.Markdown;
        emailAction.ToField = "Email";
        emailAction.FromAddress = "from@example.com";
        emailAction.FromName = "   ";
        emailAction.OutputDirectory = "C:\\out";

        var entries = emailAction.BuildActionEntries();

        var entry = Assert.Single(entries);
        Assert.Equal(EmailMergeAction.RegisteredTypeId, entry.TypeId);
        var config = Assert.IsType<EmailActionConfig>(entry.Config);
        Assert.Equal("Hello {{ Name }}", config.SubjectTemplate);
        Assert.Equal("<p>Hi {{ Name }}</p>", config.BodyTemplate);
        Assert.Equal(EmailBodyFormat.Markdown, config.BodyFormat);
        Assert.Equal("Email", config.ToField);
        Assert.Equal("from@example.com", config.FromAddress);
        Assert.Null(config.FromName); // whitespace-only FromName normalizes to null
        Assert.Equal("C:\\out", config.OutputDirectory);
    }

    [Fact]
    public void BuildActionEntries_ToFieldNull_RoundTripsAsEmptyString()
    {
        var (emailAction, _) = Create();
        emailAction.ToField = null;

        var config = Assert.IsType<EmailActionConfig>(Assert.Single(emailAction.BuildActionEntries()).Config);

        Assert.Equal(string.Empty, config.ToField);
    }

    [Fact]
    public void LoadFrom_PopulatesTabFieldsFromTheFirstEmailConfigEntry()
    {
        var (emailAction, _) = Create();
        var entry = new ActionEntry
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            Config = new EmailActionConfig
            {
                SubjectTemplate = "Subj",
                BodyTemplate = "Body",
                BodyFormat = EmailBodyFormat.Markdown,
                ToField = "Recipient",
                FromAddress = "a@b.com",
                FromName = "Sender",
                OutputDirectory = "C:\\dir",
            },
        };

        emailAction.LoadFrom([entry]);

        Assert.Equal("Subj", emailAction.SubjectTemplate);
        Assert.Equal("Body", emailAction.BodyTemplate);
        Assert.Equal(EmailBodyFormat.Markdown, emailAction.BodyFormat);
        Assert.Equal("Recipient", emailAction.ToField);
        Assert.Equal("a@b.com", emailAction.FromAddress);
        Assert.Equal("Sender", emailAction.FromName);
        Assert.Equal("C:\\dir", emailAction.OutputDirectory);
    }

    [Fact]
    public void LoadFrom_IgnoresNonEmailEntriesAndPicksTheFirstEmailOne()
    {
        var (emailAction, _) = Create();
        var emailConfig = new EmailActionConfig
        {
            SubjectTemplate = "Real",
            BodyTemplate = "Body",
            ToField = "To",
            FromAddress = "a@b.com",
            OutputDirectory = "C:\\dir",
        };

        emailAction.LoadFrom([
            new ActionEntry { TypeId = "other", Config = new OtherActionConfig() },
            new ActionEntry { TypeId = EmailMergeAction.RegisteredTypeId, Config = emailConfig },
        ]);

        Assert.Equal("Real", emailAction.SubjectTemplate);
    }

    [Fact]
    public void LoadFrom_NoEmailEntry_IsNoOp()
    {
        var (emailAction, _) = Create();
        var originalSubject = emailAction.SubjectTemplate;

        emailAction.LoadFrom([new ActionEntry { TypeId = "other", Config = new OtherActionConfig() }]);

        Assert.Equal(originalSubject, emailAction.SubjectTemplate);
    }

    /// <summary>Builds the Email editor over three filtered rows, so the preview has something
    /// to page through.</summary>
    private static (EmailActionViewModel emailAction, WorkbookFile workbook) CreateWithThreeRows()
    {
        var workbook = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Name";
            sheet.Cell(2, 1).Value = "Alice";
            sheet.Cell(3, 1).Value = "Bob";
            sheet.Cell(4, 1).Value = "Cara";
        });

        var dataSources = new DataSourcesViewModel();
        dataSources.AddDataSource(workbook.Path);
        var join = new JoinViewModel(dataSources);
        var filter = new FilterViewModel(join);
        filter.ApplyFilterCommand.Execute(null);

        var registry = new ActionRegistry();
        registry.Register(new ActionTypeRegistration
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            ConfigType = typeof(EmailActionConfig),
            CreateAction = config => new EmailMergeAction((EmailActionConfig)config),
        });

        var emailAction = new EmailActionViewModel(filter, registry) { SubjectTemplate = "Hello {{ Name }}" };
        return (emailAction, workbook);
    }

    [Fact]
    public void PreviewTemplate_StartsAtTheFirstRowAndReportsThePosition()
    {
        var (emailAction, workbook) = CreateWithThreeRows();
        using (workbook)
        {
            emailAction.PreviewTemplateCommand.Execute(null);

            Assert.Null(emailAction.PreviewError);
            Assert.Equal(0, emailAction.PreviewRowIndex);
            Assert.Equal(3, emailAction.PreviewRowCount);
            Assert.Equal("Row 1 of 3", emailAction.PreviewPositionLabel);
            Assert.Equal("Hello Alice", emailAction.RenderedSubjectPreview);
        }
    }

    [Fact]
    public void PreviewNextRow_PagesForwardRenderingEachRow()
    {
        var (emailAction, workbook) = CreateWithThreeRows();
        using (workbook)
        {
            emailAction.PreviewTemplateCommand.Execute(null);

            emailAction.PreviewNextRowCommand.Execute(null);
            Assert.Equal("Hello Bob", emailAction.RenderedSubjectPreview);
            Assert.Equal("Row 2 of 3", emailAction.PreviewPositionLabel);

            emailAction.PreviewNextRowCommand.Execute(null);
            Assert.Equal("Hello Cara", emailAction.RenderedSubjectPreview);

            emailAction.PreviewPreviousRowCommand.Execute(null);
            Assert.Equal("Hello Bob", emailAction.RenderedSubjectPreview);
        }
    }

    [Fact]
    public void PreviewPaging_IsDisabledAtEitherEnd()
    {
        var (emailAction, workbook) = CreateWithThreeRows();
        using (workbook)
        {
            emailAction.PreviewTemplateCommand.Execute(null);

            Assert.False(emailAction.PreviewPreviousRowCommand.CanExecute(null));
            Assert.True(emailAction.PreviewNextRowCommand.CanExecute(null));

            emailAction.PreviewNextRowCommand.Execute(null);
            emailAction.PreviewNextRowCommand.Execute(null);

            Assert.True(emailAction.PreviewPreviousRowCommand.CanExecute(null));
            Assert.False(emailAction.PreviewNextRowCommand.CanExecute(null));
        }
    }

    [Fact]
    public void PreviewTemplate_FilterNeverApplied_StillPreviewsAgainstTheUnfilteredRows()
    {
        // Applying a filter is optional, so the preview must work for someone who went straight
        // from Data Sources to Actions.
        var workbook = new WorkbookFile(sheet =>
        {
            sheet.Cell(1, 1).Value = "Name";
            sheet.Cell(2, 1).Value = "Alice";
            sheet.Cell(3, 1).Value = "Bob";
        });

        using (workbook)
        {
            var dataSources = new DataSourcesViewModel();
            dataSources.AddDataSource(workbook.Path);
            var filter = new FilterViewModel(new JoinViewModel(dataSources));
            Assert.Null(filter.FilteredResult);

            var registry = new ActionRegistry();
            var emailAction = new EmailActionViewModel(filter, registry) { SubjectTemplate = "Hello {{ Name }}" };

            emailAction.PreviewTemplateCommand.Execute(null);

            Assert.Null(emailAction.PreviewError);
            Assert.Equal(2, emailAction.PreviewRowCount);
            Assert.Equal("Hello Alice", emailAction.RenderedSubjectPreview);
        }
    }

    [Fact]
    public void PreviewTemplate_NothingLoadedAtAll_ReportsItInsteadOfThrowing()
    {
        var (emailAction, _) = Create();

        emailAction.PreviewTemplateCommand.Execute(null);

        Assert.NotNull(emailAction.PreviewError);
        Assert.Equal(0, emailAction.PreviewRowCount);
        Assert.Equal("No rows", emailAction.PreviewPositionLabel);
        Assert.False(emailAction.PreviewNextRowCommand.CanExecute(null));
    }
}
