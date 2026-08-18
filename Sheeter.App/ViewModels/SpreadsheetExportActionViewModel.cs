using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Sheeter.App.Models;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Export;
using Sheeter.Core.Model;
using Sheeter.Core.Templating;

namespace Sheeter.App.ViewModels;

/// <summary>Editor view model for the Spreadsheet Export action: a reorderable column list that
/// mixes merged fields with Scriban calculated columns, plus the destination path — which is
/// itself a Scriban template (see <see cref="SpreadsheetExportActionConfig.OutputFilePath"/>) so
/// a run can date-stamp its own output file.</summary>
public partial class SpreadsheetExportActionViewModel : ObservableObject, IActionEditorViewModel
{
    private readonly FilterViewModel _filterViewModel;
    private readonly ActionRegistry _actionRegistry;
    private readonly ITemplateRenderer _templateRenderer = new ScribanTemplateRenderer();

    public string DisplayName => "Spreadsheet Export";

    /// <summary>Columns in export order — the list order *is* the column order. Holds both source
    /// columns (kept in step with the merged schema by <see cref="SyncColumns"/>) and calculated
    /// columns (owned entirely by the user).</summary>
    public ObservableCollection<ExportColumnEntry> Columns { get; } = [];

    [ObservableProperty]
    private ExportColumnEntry? _selectedColumn;

    [ObservableProperty]
    private string _outputFilePath = string.Empty;

    [ObservableProperty]
    private string _sheetName = "Sheet1";

    [ObservableProperty]
    private bool _includeHeaderRow = true;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private bool _isExporting;

    /// <summary>The path <see cref="OutputFilePath"/>'s template currently renders to, refreshed
    /// as it's typed, so the user can see the date stamp they just added actually resolve.</summary>
    [ObservableProperty]
    private string? _resolvedOutputPathPreview;

    [ObservableProperty]
    private string? _previewError;

    public SpreadsheetExportActionViewModel(FilterViewModel filterViewModel, ActionRegistry actionRegistry)
    {
        _filterViewModel = filterViewModel;
        _actionRegistry = actionRegistry;

        SyncColumns();

        // AvailableFields is a computed pass-through on FilterViewModel, so it raises no
        // PropertyChanged of its own on our side — relay it explicitly or the column list
        // silently never picks up a new join/filter schema.
        _filterViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FilterViewModel.AvailableFields))
            {
                SyncColumns();
            }
        };
    }

    partial void OnOutputFilePathChanged(string value) => RefreshOutputPathPreview();

    /// <summary>Reconciles the source columns against the current merged schema: entries the user
    /// has already ordered/deselected keep their position and state, source columns that no longer
    /// exist drop out, and newly available ones are appended (selected, matching the default of
    /// "export everything"). Calculated columns are left alone throughout — they have no schema
    /// counterpart to reconcile against.</summary>
    private void SyncColumns()
    {
        var available = _filterViewModel.AvailableFields;
        var availableSet = new HashSet<string>(available, StringComparer.OrdinalIgnoreCase);

        for (var i = Columns.Count - 1; i >= 0; i--)
        {
            if (Columns[i].IsSourceColumn && !availableSet.Contains(Columns[i].Name))
            {
                Columns.RemoveAt(i);
            }
        }

        var present = new HashSet<string>(
            Columns.Where(c => c.IsSourceColumn).Select(c => c.Name), StringComparer.OrdinalIgnoreCase);

        foreach (var name in available)
        {
            if (present.Add(name))
            {
                Columns.Add(ExportColumnEntry.ForSource(name, isSelected: true));
            }
        }

        RefreshOutputPathPreview();
    }

    private void RefreshOutputPathPreview()
    {
        PreviewError = null;
        ResolvedOutputPathPreview = null;

        if (string.IsNullOrWhiteSpace(OutputFilePath))
        {
            return;
        }

        try
        {
            ResolvedOutputPathPreview = SpreadsheetExportAction.RenderOutputPath(
                OutputFilePath, _filterViewModel.FilteredResult ?? EmptyResult, _templateRenderer);
        }
        catch (TemplateException ex)
        {
            PreviewError = ex.Message;
        }
    }

    /// <summary>Stands in for the filtered rows when there aren't any yet, so the filename
    /// preview still renders (with a row count of zero) instead of going blank.</summary>
    private static MergeResult EmptyResult { get; } = new(columns: [], rows: []);

    [RelayCommand]
    private void BrowseOutputFile()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            DefaultExt = "xlsx",
            InitialDirectory = TryGetExistingDirectory(),
        };

        if (dialog.ShowDialog() == true)
        {
            OutputFilePath = dialog.FileName;
        }
    }

    /// <summary>The configured path may contain unrendered template markup, so prefer the
    /// rendered preview and only offer a directory that actually exists.</summary>
    private string? TryGetExistingDirectory()
    {
        try
        {
            var candidate = ResolvedOutputPathPreview ?? OutputFilePath;
            var directory = string.IsNullOrWhiteSpace(candidate) ? null : Path.GetDirectoryName(candidate);
            return !string.IsNullOrEmpty(directory) && Directory.Exists(directory) ? directory : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Adds a calculated column just below the current selection, so a formula can be
    /// placed next to the columns it's derived from rather than always landing at the end.</summary>
    [RelayCommand]
    private void AddCalculatedColumn()
    {
        var entry = ExportColumnEntry.ForCalculated(UniqueCalculatedColumnName(), "{{ }}", keepAsText: false);

        var index = SelectedColumn is null ? -1 : Columns.IndexOf(SelectedColumn);
        if (index >= 0)
        {
            Columns.Insert(index + 1, entry);
        }
        else
        {
            Columns.Add(entry);
        }

        SelectedColumn = entry;
    }

    private string UniqueCalculatedColumnName()
    {
        var existing = new HashSet<string>(Columns.Select(c => c.Name), StringComparer.OrdinalIgnoreCase);
        var name = "Calculated";
        var suffix = 2;
        while (!existing.Add(name))
        {
            name = $"Calculated{suffix++}";
        }

        return name;
    }

    /// <summary>Removes a calculated column. Source columns aren't removable — they come from the
    /// merged schema, and unchecking one is how you leave it out.</summary>
    [RelayCommand]
    private void RemoveCalculatedColumn(ExportColumnEntry? column)
    {
        column ??= SelectedColumn;
        if (column is null || !column.IsCalculated)
        {
            return;
        }

        Columns.Remove(column);
        SelectedColumn = Columns.FirstOrDefault();
    }

    [RelayCommand]
    private void MoveColumnUp()
    {
        var index = SelectedColumn is null ? -1 : Columns.IndexOf(SelectedColumn);
        if (index > 0)
        {
            Columns.Move(index, index - 1);
        }
    }

    [RelayCommand]
    private void MoveColumnDown()
    {
        var index = SelectedColumn is null ? -1 : Columns.IndexOf(SelectedColumn);
        if (index >= 0 && index < Columns.Count - 1)
        {
            Columns.Move(index, index + 1);
        }
    }

    [RelayCommand]
    private void SelectAllColumns() => SetAllColumnsSelected(true);

    [RelayCommand]
    private void SelectNoColumns() => SetAllColumnsSelected(false);

    private void SetAllColumnsSelected(bool isSelected)
    {
        foreach (var column in Columns)
        {
            column.IsSelected = isSelected;
        }
    }

    private SpreadsheetExportActionConfig BuildConfig() => new()
    {
        OutputFilePath = OutputFilePath,
        SheetName = string.IsNullOrWhiteSpace(SheetName) ? "Sheet1" : SheetName,
        Columns = Columns.Where(c => c.IsSelected).Select(c => c.ToConfigColumn()).ToList(),
        IncludeHeaderRow = IncludeHeaderRow,
    };

    /// <summary>Captures the current editor state for saving into a project. In-progress config
    /// (no path yet, nothing selected) round-trips fine — validation only matters at
    /// <see cref="Export"/> time.</summary>
    public ActionEntry BuildEntry() => new()
    {
        TypeId = SpreadsheetExportAction.RegisteredTypeId,
        Config = BuildConfig(),
    };

    /// <summary>Rehydrates from a saved entry. The saved list carries the selection, the order and
    /// every calculated column, so it's applied first; any source column that exists now but
    /// wasn't in the saved list is appended unselected (it was deselected when saved, or is new
    /// to the schema).</summary>
    public void LoadFrom(ActionEntry entry)
    {
        if (entry.Config is not SpreadsheetExportActionConfig config)
        {
            return;
        }

        OutputFilePath = config.OutputFilePath;
        SheetName = config.SheetName;
        IncludeHeaderRow = config.IncludeHeaderRow;

        var available = _filterViewModel.AvailableFields;

        Columns.Clear();

        // An empty saved list means "all columns" (see SpreadsheetExportActionConfig.Columns),
        // so mirror that as everything selected rather than as an empty list.
        if (config.Columns.Count == 0)
        {
            foreach (var name in available)
            {
                Columns.Add(ExportColumnEntry.ForSource(name, isSelected: true));
            }

            SelectedColumn = Columns.FirstOrDefault();
            RefreshOutputPathPreview();
            return;
        }

        var savedSourceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in config.Columns)
        {
            // A saved source column the current schema no longer has is kept rather than dropped
            // silently — losing the user's ordering the moment a join changes would be worse, and
            // the run itself reports the mismatch.
            if (!column.IsCalculated && !savedSourceNames.Add(column.Name))
            {
                continue;
            }

            Columns.Add(ExportColumnEntry.FromConfig(column, isSelected: true));
        }

        foreach (var name in available)
        {
            if (!savedSourceNames.Contains(name))
            {
                Columns.Add(ExportColumnEntry.ForSource(name, isSelected: false));
            }
        }

        SelectedColumn = Columns.FirstOrDefault();
        RefreshOutputPathPreview();
    }

    /// <summary>The editor's own Export button — runs against the current filtered rows. "Run All
    /// Actions" reaches the same code via <see cref="RunAsync"/>, so the two paths can't drift
    /// apart in what they validate or how they report.</summary>
    [RelayCommand]
    private async Task Export()
    {
        // Applying a filter is optional — GetRowsForActions applies whatever is configured (an
        // empty filter being "every row") rather than requiring a visit to the Filter tab first.
        var rows = _filterViewModel.GetRowsForActions();
        if (rows is null)
        {
            Error = _filterViewModel.Error ?? "Load a spreadsheet first — there are no rows to export.";
            Summary = string.Empty;
            return;
        }

        await RunAsync(rows, CancellationToken.None);
    }

    /// <summary>Returns the first validation problem with the current config, or null when it's
    /// runnable.</summary>
    private string? Validate()
    {
        if (string.IsNullOrWhiteSpace(OutputFilePath))
        {
            return "Choose an output file for the exported spreadsheet.";
        }

        if (!Columns.Any(c => c.IsSelected))
        {
            return "Select at least one column to export.";
        }

        var brokenColumn = Columns.FirstOrDefault(c => c.IsSelected && c.TemplateError is not null);
        return brokenColumn is null
            ? null
            : $"Calculated column '{brokenColumn.Name}' has an invalid template: {brokenColumn.TemplateError}";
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
                ActionTypeId = SpreadsheetExportAction.RegisteredTypeId,
                SucceededCount = 0,
                Failures = [new ActionRowFailure { RowIndex = null, Message = validationError }],
            };
        }

        var action = _actionRegistry.CreateAction(BuildEntry());
        var ctx = new ActionRunContext
        {
            TemplateRenderer = _templateRenderer,
            OutputDirectory = TryGetExistingDirectory() ?? Directory.GetCurrentDirectory(),
        };

        IsExporting = true;
        try
        {
            var result = await action.RunAsync(rows, ctx, ct);
            Summary = $"{result.SucceededCount} row(s) exported, {result.Failures.Count} failed";
            if (result.HasFailures)
            {
                Error = string.Join(
                    Environment.NewLine,
                    result.Failures.Select(f => f.RowIndex is null ? f.Message : $"Row {f.RowIndex}: {f.Message}"));
            }

            RefreshOutputPathPreview();
            return result;
        }
        finally
        {
            IsExporting = false;
        }
    }
}
