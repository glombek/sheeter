using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Email;
using Sheeter.Core.Model;
using Sheeter.Core.Templating;

namespace Sheeter.App.ViewModels;

public partial class EmailActionViewModel : ObservableObject, IActionEditorViewModel
{
    private readonly FilterViewModel _filterViewModel;
    private readonly ActionRegistry _actionRegistry;
    private readonly ITemplateRenderer _templateRenderer = new ScribanTemplateRenderer();

    public string DisplayName => "Email";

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

    /// <summary>Which filtered row the preview is rendered against. Kept as an index rather than
    /// a row reference so it survives the rows being re-filtered underneath it (it's re-clamped
    /// against the current row count on every render).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewPositionLabel))]
    [NotifyCanExecuteChangedFor(nameof(PreviewPreviousRowCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviewNextRowCommand))]
    private int _previewRowIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewPositionLabel))]
    [NotifyCanExecuteChangedFor(nameof(PreviewPreviousRowCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviewNextRowCommand))]
    private int _previewRowCount;

    public string PreviewPositionLabel =>
        PreviewRowCount == 0 ? "No rows" : $"Row {PreviewRowIndex + 1} of {PreviewRowCount}";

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

    /// <summary>Starts (or restarts) the preview at the first filtered row.</summary>
    [RelayCommand]
    private void PreviewTemplate()
    {
        PreviewRowIndex = 0;
        RenderPreview();
    }

    [RelayCommand(CanExecute = nameof(CanPreviewPreviousRow))]
    private void PreviewPreviousRow()
    {
        PreviewRowIndex--;
        RenderPreview();
    }

    private bool CanPreviewPreviousRow() => PreviewRowCount > 0 && PreviewRowIndex > 0;

    [RelayCommand(CanExecute = nameof(CanPreviewNextRow))]
    private void PreviewNextRow()
    {
        PreviewRowIndex++;
        RenderPreview();
    }

    private bool CanPreviewNextRow() => PreviewRowIndex < PreviewRowCount - 1;

    /// <summary>Renders the subject/body templates against the row at <see cref="PreviewRowIndex"/>.
    /// The index is clamped against the live row count first, so paging still lands somewhere
    /// sensible if the filter has been re-applied (or the rows have gone away entirely) since the
    /// last preview.</summary>
    private void RenderPreview()
    {
        PreviewError = null;
        RenderedSubjectPreview = null;
        RenderedBodyPreview = null;

        var rows = _filterViewModel.GetRowsForActions()?.Rows;
        PreviewRowCount = rows?.Count ?? 0;

        if (rows is null || rows.Count == 0)
        {
            PreviewRowIndex = 0;
            PreviewError = rows is null
                ? _filterViewModel.Error ?? "Load a spreadsheet first — there are no rows to preview against."
                : "No rows matched the filter, so there's nothing to preview.";
            return;
        }

        PreviewRowIndex = Math.Clamp(PreviewRowIndex, 0, rows.Count - 1);
        var row = rows[PreviewRowIndex];

        try
        {
            RenderedSubjectPreview = _templateRenderer.Render(SubjectTemplate, row.Fields);
            var renderedBody = _templateRenderer.Render(BodyTemplate, row.Fields);
            RenderedBodyPreview = BodyFormat == EmailBodyFormat.Markdown
                ? MarkdownRenderer.ToHtml(renderedBody)
                : renderedBody;
        }
        catch (TemplateException ex)
        {
            PreviewError = ex.Message;
        }
    }

    private EmailActionConfig BuildConfig() => new()
    {
        SubjectTemplate = SubjectTemplate,
        BodyTemplate = BodyTemplate,
        BodyFormat = BodyFormat,
        ToField = ToField ?? string.Empty,
        FromAddress = FromAddress,
        FromName = string.IsNullOrWhiteSpace(FromName) ? null : FromName,
        OutputDirectory = OutputDirectory,
    };

    /// <summary>Captures the current Email tab config for saving into a project — always
    /// returns one entry; in-progress/incomplete config round-trips fine since validation only
    /// matters at <see cref="Generate"/> time.</summary>
    public IReadOnlyList<ActionEntry> BuildActionEntries() =>
        [new ActionEntry { TypeId = EmailMergeAction.RegisteredTypeId, Config = BuildConfig() }];

    /// <summary>Rehydrates the Email tab from a saved project's first <see cref="EmailActionConfig"/>
    /// entry, if any — other action types are ignored since this tab only edits Email.</summary>
    public void LoadFrom(IReadOnlyList<ActionEntry> entries)
    {
        var emailConfig = entries.Select(e => e.Config).OfType<EmailActionConfig>().FirstOrDefault();
        if (emailConfig is null)
        {
            return;
        }

        SubjectTemplate = emailConfig.SubjectTemplate;
        BodyTemplate = emailConfig.BodyTemplate;
        BodyFormat = emailConfig.BodyFormat;
        ToField = emailConfig.ToField;
        FromAddress = emailConfig.FromAddress;
        FromName = emailConfig.FromName;
        OutputDirectory = emailConfig.OutputDirectory;
    }

    ActionEntry IActionEditorViewModel.BuildEntry() => BuildActionEntries().Single();

    void IActionEditorViewModel.LoadFrom(ActionEntry entry) => LoadFrom([entry]);

    /// <summary>Directory the body template was last saved to or loaded from, so the next
    /// Save/Load dialog opens there instead of always starting at the OS default.</summary>
    private string? _lastTemplatePath;

    [RelayCommand]
    private void SaveBodyTemplate()
    {
        var extension = BodyFormat == EmailBodyFormat.Html ? "scriban-html" : "scriban-md";
        var dialog = new SaveFileDialog
        {
            Filter = $"Scriban Template (*.{extension})|*.{extension}",
            InitialDirectory = _lastTemplatePath is not null ? Path.GetDirectoryName(_lastTemplatePath) : null,
        };
        if (dialog.ShowDialog() == true)
        {
            File.WriteAllText(dialog.FileName, BodyTemplate);
            _lastTemplatePath = dialog.FileName;
        }
    }

    [RelayCommand]
    private void LoadBodyTemplate()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Scriban Template (*.scriban-html;*.scriban-md)|*.scriban-html;*.scriban-md|All Files (*.*)|*.*",
            InitialDirectory = _lastTemplatePath is not null ? Path.GetDirectoryName(_lastTemplatePath) : null,
        };
        if (dialog.ShowDialog() == true)
        {
            BodyTemplate = File.ReadAllText(dialog.FileName);
            _lastTemplatePath = dialog.FileName;
        }
    }

    [RelayCommand]
    private void BrowseOutputDirectory()
    {
        var dialog = new OpenFolderDialog
        {
            InitialDirectory = !string.IsNullOrWhiteSpace(OutputDirectory) && Directory.Exists(OutputDirectory)
                ? OutputDirectory
                : null,
        };
        if (dialog.ShowDialog() == true)
        {
            OutputDirectory = dialog.FolderName;
        }
    }

    /// <summary>The Email tab's own Generate button — runs against the current filtered rows.
    /// "Run All Actions" reaches the same code via <see cref="RunAsync"/>, so the two paths can't
    /// drift apart in what they validate or how they report.</summary>
    [RelayCommand]
    private async Task Generate()
    {
        // Applying a filter is optional — GetRowsForActions applies whatever is configured (an
        // empty filter being "every row") rather than requiring a visit to the Filter tab first.
        var rows = _filterViewModel.GetRowsForActions();
        if (rows is null)
        {
            Error = _filterViewModel.Error ?? "Load a spreadsheet first — there are no rows to generate emails from.";
            Summary = string.Empty;
            return;
        }

        await RunAsync(rows, CancellationToken.None);
    }

    /// <summary>Returns the first validation problem with the current config, or null when it's
    /// runnable.</summary>
    private string? Validate()
    {
        if (string.IsNullOrWhiteSpace(ToField))
        {
            return "Choose which field holds each row's recipient address.";
        }

        if (string.IsNullOrWhiteSpace(FromAddress))
        {
            return "Enter a From address.";
        }

        if (string.IsNullOrWhiteSpace(OutputDirectory))
        {
            return "Choose an output folder for the generated .eml files.";
        }

        return null;
    }

    public async Task<ActionRunResult> RunAsync(MergeResult rows, CancellationToken ct)
    {
        Error = null;
        Summary = string.Empty;

        var validationError = Validate();
        if (validationError is not null)
        {
            Error = validationError;
            return new ActionRunResult
            {
                ActionTypeId = EmailMergeAction.RegisteredTypeId,
                SucceededCount = 0,
                Failures = [new ActionRowFailure { RowIndex = null, Message = validationError }],
            };
        }

        var action = _actionRegistry.CreateAction(
            new ActionEntry { TypeId = EmailMergeAction.RegisteredTypeId, Config = BuildConfig() });
        var ctx = new ActionRunContext { TemplateRenderer = _templateRenderer, OutputDirectory = OutputDirectory };

        IsGenerating = true;
        try
        {
            var result = await action.RunAsync(rows, ctx, ct);
            Summary = $"{result.SucceededCount} succeeded, {result.Failures.Count} failed";
            if (result.HasFailures)
            {
                Error = string.Join(
                    Environment.NewLine,
                    result.Failures.Select(f => f.RowIndex is null ? f.Message : $"Row {f.RowIndex}: {f.Message}"));
            }

            return result;
        }
        finally
        {
            IsGenerating = false;
        }
    }
}
