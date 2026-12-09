using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Webhook;
using Sheeter.Core.Model;
using Sheeter.Core.Templating;

namespace Sheeter.App.ViewModels;

/// <summary>One editable request header on the Webhook editor.</summary>
public partial class WebhookHeaderEntry : ObservableObject
{
    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _value = string.Empty;
}

/// <summary>Editor for a <see cref="WebhookMergeAction"/>. Preview only renders the JSON that
/// would be sent; nothing goes over the network until Send (or "Run All Actions") calls
/// <see cref="RunAsync"/>.</summary>
public partial class WebhookActionViewModel : ObservableObject, IActionEditorViewModel
{
    private readonly FilterViewModel _filterViewModel;
    private readonly ActionRegistry _actionRegistry;
    private readonly ITemplateRenderer _templateRenderer = new ScribanTemplateRenderer();

    public string DisplayName => "Webhook";

    public IReadOnlyList<string> AvailableFields => _filterViewModel.AvailableFields;
    public IReadOnlyList<string> Methods { get; } = WebhookMergeAction.SupportedMethods;
    public IReadOnlyList<ActionScope> Scopes { get; } = Enum.GetValues<ActionScope>();

    public ObservableCollection<WebhookHeaderEntry> Headers { get; } = [];

    [ObservableProperty]
    private string _url = string.Empty;

    [ObservableProperty]
    private string _method = "POST";

    /// <summary>Empty means "send each row's fields as a JSON object".</summary>
    [ObservableProperty]
    private string _bodyTemplate = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBatch))]
    private ActionScope _scope = ActionScope.PerRow;

    [ObservableProperty]
    private string? _batchWrapperProperty;

    [ObservableProperty]
    private WebhookHeaderEntry? _selectedHeader;

    [ObservableProperty]
    private string? _renderedPreview;

    [ObservableProperty]
    private string? _previewError;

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

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private bool _isSending;

    public bool IsBatch => Scope == ActionScope.Batch;

    /// <summary>Batch preview only: how many rows rendered and are in the previewed body.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewPositionLabel))]
    private int _batchPreviewRowCount;

    public string PreviewPositionLabel => PreviewRowCount == 0
        ? "No rows"
        : IsBatch
            ? BatchPreviewRowCount == PreviewRowCount
                ? $"All {PreviewRowCount} rows"
                : $"{BatchPreviewRowCount} of {PreviewRowCount} rows"
            : $"Row {PreviewRowIndex + 1} of {PreviewRowCount}";

    public WebhookActionViewModel(FilterViewModel filterViewModel, ActionRegistry actionRegistry)
    {
        _filterViewModel = filterViewModel;
        _actionRegistry = actionRegistry;

        // AvailableFields is a pass-through, so relay its change for bound controls to refresh.
        _filterViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FilterViewModel.AvailableFields))
            {
                OnPropertyChanged(nameof(AvailableFields));
            }
        };
    }

    partial void OnScopeChanged(ActionScope value)
    {
        OnPropertyChanged(nameof(PreviewPositionLabel));
        PreviewPreviousRowCommand.NotifyCanExecuteChanged();
        PreviewNextRowCommand.NotifyCanExecuteChanged();
        if (RenderedPreview is not null || PreviewError is not null)
        {
            RenderPreview();
        }
    }

    [RelayCommand]
    private void AddHeader()
    {
        var header = new WebhookHeaderEntry();
        Headers.Add(header);
        SelectedHeader = header;
    }

    [RelayCommand]
    private void RemoveHeader(WebhookHeaderEntry? header)
    {
        if (header is not null)
        {
            Headers.Remove(header);
        }
    }

    /// <summary>Inserts <c>{{ Field }}</c> for a merged field into the body template, written so
    /// the value comes out as valid JSON whatever it holds. The field is written the way the
    /// renderer exposes it ("First Name" as First_Name), so the reference resolves.</summary>
    [RelayCommand]
    private void InsertField(string? field)
    {
        if (!string.IsNullOrEmpty(field))
        {
            BodyTemplate += $"{{{{ {ScribanTemplateRenderer.ToTemplateReference(field)} | object.to_json }}}}";
        }
    }

    /// <summary>Starts (or restarts) the preview at the first row. Never sends anything.</summary>
    [RelayCommand]
    private void Preview()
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

    private bool CanPreviewPreviousRow() => !IsBatch && PreviewRowCount > 0 && PreviewRowIndex > 0;

    [RelayCommand(CanExecute = nameof(CanPreviewNextRow))]
    private void PreviewNextRow()
    {
        PreviewRowIndex++;
        RenderPreview();
    }

    private bool CanPreviewNextRow() => !IsBatch && PreviewRowIndex < PreviewRowCount - 1;

    /// <summary>Shows the JSON body for the current row, or for the whole batch, exactly as
    /// <see cref="WebhookMergeAction"/> would build it.</summary>
    private void RenderPreview()
    {
        PreviewError = null;
        RenderedPreview = null;

        var rows = _filterViewModel.GetRowsForActions()?.Rows;
        BatchPreviewRowCount = rows?.Count ?? 0;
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
        var config = BuildConfig();

        try
        {
            if (IsBatch)
            {
                var bodies = new List<JsonNode?>();
                var problems = new List<string>();
                for (var i = 0; i < rows.Count; i++)
                {
                    try
                    {
                        bodies.Add(WebhookPayloadBuilder.BuildRow(config, rows[i], _templateRenderer));
                    }
                    catch (Exception ex) when (ex is TemplateException or ActionException)
                    {
                        // Mirrors the run: a broken row is left out of the batch and reported.
                        // Numbered from 1, like the "Row 1 of N" per-row preview.
                        problems.Add($"Row {i + 1}: {ex.Message}");
                    }
                }

                if (problems.Count > 0)
                {
                    PreviewError = $"{problems.Count} of {rows.Count} row(s) would be left out:"
                        + Environment.NewLine + string.Join(Environment.NewLine, problems);
                }

                BatchPreviewRowCount = bodies.Count;
                RenderedPreview = WebhookPayloadBuilder.ToJson(WebhookPayloadBuilder.BuildBatch(config, bodies), indented: true);
            }
            else
            {
                RenderedPreview = WebhookPayloadBuilder.ToJson(
                    WebhookPayloadBuilder.BuildRow(config, rows[PreviewRowIndex], _templateRenderer), indented: true);
            }
        }
        catch (Exception ex) when (ex is TemplateException or ActionException)
        {
            PreviewError = ex.Message;
        }
    }

    private WebhookActionConfig BuildConfig() => new()
    {
        Url = (Url ?? string.Empty).Trim(),
        Method = Method,
        Headers = Headers
            .Where(h => !string.IsNullOrWhiteSpace(h.Name) || !string.IsNullOrWhiteSpace(h.Value))
            .Select(h => new WebhookHeader { Name = h.Name.Trim(), Value = h.Value })
            .ToList(),
        BodyTemplate = BodyTemplate,
        Scope = Scope,
        BatchWrapperProperty = string.IsNullOrWhiteSpace(BatchWrapperProperty) ? null : BatchWrapperProperty.Trim(),
    };

    public ActionEntry BuildEntry() => new() { TypeId = WebhookMergeAction.RegisteredTypeId, Config = BuildConfig() };

    public void LoadFrom(ActionEntry entry)
    {
        if (entry.Config is not WebhookActionConfig config)
        {
            return;
        }

        // A hand-edited project can carry nulls the editor never writes; read them as empty.
        Url = config.Url ?? string.Empty;
        Method = Methods.FirstOrDefault(m => m.Equals(config.Method, StringComparison.OrdinalIgnoreCase)) ?? config.Method ?? "POST";
        Headers.Clear();
        foreach (var header in (config.Headers ?? []).Where(h => h is not null))
        {
            Headers.Add(new WebhookHeaderEntry { Name = header.Name ?? string.Empty, Value = header.Value ?? string.Empty });
        }

        BodyTemplate = config.BodyTemplate ?? string.Empty;
        Scope = config.Scope;
        BatchWrapperProperty = config.BatchWrapperProperty;
    }

    /// <summary>Where the body template was last saved to or loaded from, so the next dialog
    /// opens there.</summary>
    private string? _lastTemplatePath;

    [RelayCommand]
    private void SaveBodyTemplate()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Scriban JSON Template (*.scriban-json)|*.scriban-json",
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
            Filter = "Scriban JSON Template (*.scriban-json)|*.scriban-json|All Files (*.*)|*.*",
            InitialDirectory = _lastTemplatePath is not null ? Path.GetDirectoryName(_lastTemplatePath) : null,
        };
        if (dialog.ShowDialog() == true)
        {
            BodyTemplate = File.ReadAllText(dialog.FileName);
            _lastTemplatePath = dialog.FileName;
        }
    }

    /// <summary>The editor's own Send button. "Run All Actions" reaches the same code via
    /// <see cref="RunAsync"/>, so the two can't drift apart.</summary>
    [RelayCommand]
    private async Task Send()
    {
        var rows = _filterViewModel.GetRowsForActions();
        if (rows is null)
        {
            Error = _filterViewModel.Error ?? "Load a spreadsheet first — there are no rows to send.";
            Summary = string.Empty;
            return;
        }

        await RunAsync(rows, CancellationToken.None);
    }

    public async Task<ActionRunResult> RunAsync(MergeResult rows, CancellationToken ct)
    {
        Error = null;
        Summary = string.Empty;

        var config = BuildConfig();
        var validationError = WebhookMergeAction.Validate(config);
        if (validationError is not null)
        {
            Error = validationError;
            return new ActionRunResult
            {
                ActionTypeId = WebhookMergeAction.RegisteredTypeId,
                SucceededCount = 0,
                Failures = [new ActionRowFailure { RowIndex = null, Message = validationError }],
            };
        }

        var action = _actionRegistry.CreateAction(BuildEntry());
        var ctx = new ActionRunContext { TemplateRenderer = _templateRenderer, OutputDirectory = Directory.GetCurrentDirectory() };

        IsSending = true;
        try
        {
            var result = await action.RunAsync(rows, ctx, ct);
            Summary = config.Scope == ActionScope.Batch
                ? result.SucceededCount > 0
                    ? $"Sent 1 request with {result.SucceededCount} row(s), {result.Failures.Count} problem(s)"
                    : $"Nothing sent, {result.Failures.Count} problem(s)"
                : $"{result.SucceededCount} request(s) sent, {result.Failures.Count} failed";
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
            IsSending = false;
        }
    }
}
