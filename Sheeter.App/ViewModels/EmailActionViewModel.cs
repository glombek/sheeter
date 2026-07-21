using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Email;
using Sheeter.Core.Templating;

namespace Sheeter.App.ViewModels;

public partial class EmailActionViewModel : ObservableObject
{
    private readonly FilterViewModel _filterViewModel;
    private readonly ActionRegistry _actionRegistry;
    private readonly ITemplateRenderer _templateRenderer = new ScribanTemplateRenderer();

    public IReadOnlyList<string> AvailableFields => _filterViewModel.AvailableFields;
    public IReadOnlyList<EmailBodyFormat> BodyFormats { get; } = Enum.GetValues<EmailBodyFormat>();

    [ObservableProperty]
    private string _subjectTemplate = "Hello {{ Name }}";

    [ObservableProperty]
    private string _bodyTemplate = "<p>Hello {{ Name }},</p>";

    [ObservableProperty]
    private EmailBodyFormat _bodyFormat = EmailBodyFormat.Html;

    [ObservableProperty]
    private string? _toField;

    [ObservableProperty]
    private string _fromAddress = string.Empty;

    [ObservableProperty]
    private string? _fromName;

    [ObservableProperty]
    private string _outputDirectory = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private bool _isGenerating;

    [ObservableProperty]
    private string? _renderedSubjectPreview;

    [ObservableProperty]
    private string? _renderedBodyPreview;

    [ObservableProperty]
    private string? _previewError;

    public EmailActionViewModel(FilterViewModel filterViewModel, ActionRegistry actionRegistry)
    {
        _filterViewModel = filterViewModel;
        _actionRegistry = actionRegistry;

        // FilterViewModel.AvailableFields is our own AvailableFields' only data source, but it's
        // a pass-through computed property — relay the change so bound ComboBoxes refresh.
        _filterViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FilterViewModel.AvailableFields))
            {
                OnPropertyChanged(nameof(AvailableFields));
            }
        };
    }

    [RelayCommand]
    private void PreviewTemplate()
    {
        PreviewError = null;
        RenderedSubjectPreview = null;
        RenderedBodyPreview = null;

        var sampleRow = _filterViewModel.FilteredResult?.Rows.FirstOrDefault();
        if (sampleRow is null)
        {
            PreviewError = "Apply a filter first to preview against a sample row.";
            return;
        }

        try
        {
            RenderedSubjectPreview = _templateRenderer.Render(SubjectTemplate, sampleRow.Fields);
            var renderedBody = _templateRenderer.Render(BodyTemplate, sampleRow.Fields);
            RenderedBodyPreview = BodyFormat == EmailBodyFormat.Markdown
                ? MarkdownRenderer.ToHtml(renderedBody)
                : renderedBody;
        }
        catch (TemplateException ex)
        {
            PreviewError = ex.Message;
        }
    }

    [RelayCommand]
    private void BrowseOutputDirectory()
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() == true)
        {
            OutputDirectory = dialog.FolderName;
        }
    }

    [RelayCommand]
    private async Task Generate()
    {
        Error = null;
        Summary = string.Empty;

        var rows = _filterViewModel.FilteredResult;
        if (rows is null)
        {
            Error = "Apply a filter first to produce the rows to generate emails from.";
            return;
        }

        if (string.IsNullOrWhiteSpace(ToField))
        {
            Error = "Choose which field holds each row's recipient address.";
            return;
        }

        if (string.IsNullOrWhiteSpace(FromAddress))
        {
            Error = "Enter a From address.";
            return;
        }

        if (string.IsNullOrWhiteSpace(OutputDirectory))
        {
            Error = "Choose an output folder for the generated .eml files.";
            return;
        }

        var entry = new ActionEntry
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            Config = new EmailActionConfig
            {
                SubjectTemplate = SubjectTemplate,
                BodyTemplate = BodyTemplate,
                BodyFormat = BodyFormat,
                ToField = ToField,
                FromAddress = FromAddress,
                FromName = string.IsNullOrWhiteSpace(FromName) ? null : FromName,
                OutputDirectory = OutputDirectory,
            },
        };

        var action = _actionRegistry.CreateAction(entry);
        var ctx = new ActionRunContext { TemplateRenderer = _templateRenderer, OutputDirectory = OutputDirectory };

        IsGenerating = true;
        try
        {
            var result = await action.RunAsync(rows, ctx, CancellationToken.None);
            Summary = $"{result.SucceededCount} succeeded, {result.Failures.Count} failed";
            if (result.HasFailures)
            {
                Error = string.Join(
                    Environment.NewLine,
                    result.Failures.Select(f => $"Row {f.RowIndex}: {f.Message}"));
            }
        }
        finally
        {
            IsGenerating = false;
        }
    }
}
