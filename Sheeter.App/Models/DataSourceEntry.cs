using System.Collections.ObjectModel;
using System.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using Sheeter.Core.DataSources;
using Sheeter.Core.Model;

namespace Sheeter.App.Models;

/// <summary>One row in the Data Sources tab: a spreadsheet/sheet pick plus the loaded data, if any.</summary>
public partial class DataSourceEntry : ObservableObject
{
    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _filePath = string.Empty;

    [ObservableProperty]
    private string? _selectedSheetName;

    [ObservableProperty]
    private DataSource? _dataSource;

    [ObservableProperty]
    private DataTable? _previewTable;

    [ObservableProperty]
    private string? _loadError;

    public ObservableCollection<string> AvailableSheets { get; } = [];

    /// <summary>The loaded columns with their inferred and chosen types, for the type pickers in
    /// the preview's column headers.</summary>
    public ObservableCollection<ColumnTypeEntry> Columns { get; } = [];

    /// <summary>Types the user chose that differ from what was inferred, by column name. Kept
    /// apart from the loaded <see cref="DataSource"/> so they survive a reload, a sheet switch or
    /// a "Replace…" — re-applied to every column that still exists.</summary>
    private readonly Dictionary<string, ColumnType> _typeOverrides = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, ColumnType> TypeOverrides => _typeOverrides;

    /// <summary>The type picker for the named loaded column, if there is one.</summary>
    public ColumnTypeEntry? FindColumn(string name) =>
        Columns.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Raised when the user changes a column's type, so the join and filter re-run with it.</summary>
    public event EventHandler? ColumnTypesChanged;

    /// <summary>Replaces the overrides (e.g. from a saved project) and applies them to the loaded
    /// data. A saved type that matches what was inferred isn't kept as an override, so the column
    /// goes on following its data, and nor is a type that isn't defined (e.g. a number from a
    /// hand-edited project file), which leaves the column at its inferred type.</summary>
    public void SetTypeOverrides(IReadOnlyDictionary<string, ColumnType>? overrides)
    {
        _typeOverrides.Clear();
        foreach (var (name, type) in overrides ?? new Dictionary<string, ColumnType>())
        {
            if (!Enum.IsDefined(type))
            {
                continue;
            }

            var column = FindColumn(name);
            if (column is null || column.InferredType != type)
            {
                _typeOverrides[name] = type;
            }
        }

        ApplyTypeOverrides(DataSource);

        // The preview's column headers hold the type pickers for the columns as they were, so
        // rebuild the preview to give it the new ones.
        PreviewTable = DataSource is null ? null : BuildPreviewTable(DataSource);
    }

    private static DataTable BuildPreviewTable(DataSource source) =>
        DataTableConverter.Build(
            source.Columns,
            source.Rows.Count,
            (i, field) => source.Rows[i].TryGetValue(field, out var value) ? value : null);

    /// <summary>Sets each loaded column's type from the overrides (or back to its inferred type)
    /// and rebuilds <see cref="Columns"/>.</summary>
    private void ApplyTypeOverrides(DataSource? source)
    {
        Columns.Clear();
        if (source is null)
        {
            return;
        }

        foreach (var column in source.Columns)
        {
            var inferred = _inferredTypes.TryGetValue(column.Name, out var type) ? type : column.Type;
            column.Type = _typeOverrides.TryGetValue(column.Name, out var chosen) ? chosen : inferred;
            Columns.Add(new ColumnTypeEntry(column.Name, inferred, column.Type, column.HasMixedValues, OnColumnTypeChanged));
        }
    }

    private readonly Dictionary<string, ColumnType> _inferredTypes = new(StringComparer.OrdinalIgnoreCase);

    private void OnColumnTypeChanged(ColumnTypeEntry entry)
    {
        if (entry.IsOverridden)
        {
            _typeOverrides[entry.Name] = entry.Type;
        }
        else
        {
            _typeOverrides.Remove(entry.Name);
        }

        var column = DataSource?.Columns.FirstOrDefault(c => string.Equals(c.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
        if (column is not null)
        {
            column.Type = entry.Type;
        }

        ColumnTypesChanged?.Invoke(this, EventArgs.Empty);
    }

    // Renaming the source re-loads so DataSource.Name (used to qualify join columns) never
    // drifts from the name shown in the UI, and picking a sheet loads it immediately — there's
    // no separate manual "Load" step for the user to remember to click.
    partial void OnNameChanged(string value)
    {
        if (DataSource is not null)
        {
            Load();
        }
    }

    // Whenever there's no loaded data (a failed load or "Replace…", or no sheet to load), the
    // type pickers go with it, rather than showing the previous file's columns with
    // pickers that no longer affect anything. The overrides themselves are kept for the next load.
    partial void OnDataSourceChanged(DataSource? value)
    {
        if (value is null)
        {
            Columns.Clear();
        }
    }

    partial void OnSelectedSheetNameChanged(string? value)
    {
        if (value is not null)
        {
            Load();
        }
    }

    public void Load()
    {
        if (string.IsNullOrWhiteSpace(SelectedSheetName))
        {
            LoadError = "Select a sheet first.";
            DataSource = null;
            PreviewTable = null;
            return;
        }

        try
        {
            var loaded = ExcelDataSourceLoader.Load(FilePath, SelectedSheetName, Name);
            _inferredTypes.Clear();
            foreach (var column in loaded.Columns)
            {
                _inferredTypes[column.Name] = column.Type;
            }

            // Applied before DataSource is set: setting it re-runs the join and filter, which must
            // see the chosen types. And before PreviewTable is set, as the preview's column
            // headers pick up their type pickers from Columns.
            ApplyTypeOverrides(loaded);
            DataSource = loaded;
            PreviewTable = BuildPreviewTable(loaded);
            LoadError = null;
        }
        catch (Exception ex)
        {
            LoadError = ex.Message;
            DataSource = null;
            PreviewTable = null;
        }
    }
}
