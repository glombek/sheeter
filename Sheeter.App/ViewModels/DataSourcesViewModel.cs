using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Sheeter.App.Models;
using Sheeter.Core.DataSources;
using Sheeter.Core.Model;
using Sheeter.Core.Projects;

namespace Sheeter.App.ViewModels;

public partial class DataSourcesViewModel : ObservableObject
{
    public ObservableCollection<DataSourceEntry> Sources { get; } = [];

    /// <summary>Raised whenever the loaded data behind any source changes — a "Replace…", a sheet
    /// switch, a rename-triggered reload, or a source being added/removed. The downstream stages
    /// listen for this (<c>JoinViewModel</c>, which then chains on to <c>FilterViewModel</c>) so a
    /// replaced spreadsheet re-runs the join and filter instead of leaving their previous results
    /// on screen, silently computed from data that's no longer loaded.</summary>
    public event EventHandler? SourceDataChanged;

    /// <summary>Set while <see cref="LoadFrom"/> rebuilds the whole list, so opening a project
    /// fires one <see cref="SourceDataChanged"/> at the end rather than one per source — each of
    /// which would otherwise re-run the *previous* project's join against half-loaded sources.</summary>
    private bool _suppressSourceDataChanged;

    [ObservableProperty]
    private DataSourceEntry? _selectedSource;

    public DataSourcesViewModel()
    {
        Sources.CollectionChanged += OnSourcesCollectionChanged;
    }

    private void OnSourcesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var entry in e.OldItems?.OfType<DataSourceEntry>() ?? [])
        {
            entry.PropertyChanged -= OnSourceEntryPropertyChanged;
            entry.ColumnTypesChanged -= OnSourceColumnTypesChanged;
        }

        foreach (var entry in e.NewItems?.OfType<DataSourceEntry>() ?? [])
        {
            entry.PropertyChanged += OnSourceEntryPropertyChanged;
            entry.ColumnTypesChanged += OnSourceColumnTypesChanged;
        }

        RaiseSourceDataChanged();
    }

    private void OnSourceEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DataSourceEntry.DataSource))
        {
            RaiseSourceDataChanged();
        }
    }

    // A changed column type changes how the join and filter compare values, so it re-runs them
    // just like a reload does.
    private void OnSourceColumnTypesChanged(object? sender, EventArgs e) => RaiseSourceDataChanged();

    private void RaiseSourceDataChanged()
    {
        if (!_suppressSourceDataChanged)
        {
            SourceDataChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Directory the "Add Data Source" dialog last picked a file from — there's no
    /// "current" file to anchor a brand-new source to, so it just remembers the last one picked.</summary>
    private string? _lastAddedDirectory;

    [RelayCommand]
    private void AddDataSource()
    {
        var dialog = new OpenFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx", InitialDirectory = _lastAddedDirectory };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        _lastAddedDirectory = Path.GetDirectoryName(dialog.FileName);
        AddDataSource(dialog.FileName);
    }

    /// <summary>Adds one workbook by path without a file dialog — used for command-line-supplied
    /// spreadsheet paths at startup (see <c>App.xaml.cs</c>).</summary>
    public void AddDataSource(string filePath)
    {
        var entry = new DataSourceEntry
        {
            Name = Path.GetFileNameWithoutExtension(filePath),
            FilePath = filePath,
        };

        try
        {
            foreach (var sheetName in ExcelDataSourceLoader.GetSheetNames(filePath))
            {
                entry.AvailableSheets.Add(sheetName);
            }

            entry.SelectedSheetName = entry.AvailableSheets.FirstOrDefault();
        }
        catch (Exception ex)
        {
            entry.LoadError = ex.Message;
        }

        Sources.Add(entry);
        SelectedSource = entry;
    }

    [RelayCommand]
    private void RemoveDataSource(DataSourceEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        Sources.Remove(entry);
        if (ReferenceEquals(SelectedSource, entry))
        {
            SelectedSource = Sources.FirstOrDefault();
        }
    }

    [RelayCommand]
    private void ReplaceDataSource(DataSourceEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        var currentDirectory = Path.GetDirectoryName(entry.FilePath);
        var dialog = new OpenFileDialog
        {
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            InitialDirectory = string.IsNullOrEmpty(currentDirectory) ? _lastAddedDirectory : currentDirectory,
        };
        if (dialog.ShowDialog() == true)
        {
            _lastAddedDirectory = Path.GetDirectoryName(dialog.FileName);
            ReplaceFile(entry, dialog.FileName);
        }
    }

    /// <summary>Repoints an existing row at a different workbook — e.g. a moved/renamed file, or a
    /// newer version of the same spreadsheet — without touching <see cref="DataSourceEntry.Name"/>,
    /// which is what any existing Join/Filter/Email config is keyed on. Keeps the previously
    /// selected sheet name if the new workbook still has it, otherwise falls back to the first
    /// available sheet.</summary>
    public void ReplaceFile(DataSourceEntry entry, string filePath)
    {
        var previousSheetName = entry.SelectedSheetName;

        entry.FilePath = filePath;
        entry.LoadError = null;
        entry.AvailableSheets.Clear();

        try
        {
            foreach (var sheetName in ExcelDataSourceLoader.GetSheetNames(filePath))
            {
                entry.AvailableSheets.Add(sheetName);
            }

            entry.SelectedSheetName = previousSheetName is not null && entry.AvailableSheets.Contains(previousSheetName)
                ? previousSheetName
                : entry.AvailableSheets.FirstOrDefault();

            // [ObservableProperty]-generated setters no-op when the new value equals the old one
            // (e.g. the replacement workbook also has "Sheet1" selected) — force the reload
            // explicitly rather than relying solely on OnSelectedSheetNameChanged firing.
            entry.Load();
        }
        catch (Exception ex)
        {
            entry.LoadError = ex.Message;
            entry.DataSource = null; // also clears the entry's Columns, see DataSourceEntry.OnDataSourceChanged
            entry.PreviewTable = null;
        }
    }

    /// <summary>Captures every loaded source as a re-openable reference (file/sheet + the column
    /// types the user overrode, if any) — the rows themselves are re-read from disk on load, never
    /// saved. Inferred types aren't saved: they're inferred again on open, so a column whose data
    /// has changed since follows its data rather than staying locked to what was inferred
    /// before. An override for a column the current file doesn't have is still saved, so it
    /// comes back if a later file has that column again.</summary>
    public IReadOnlyList<DataSourceDefinition> BuildDefinitions() =>
        Sources
            .Where(s => s.DataSource is not null)
            .Select(s => new DataSourceDefinition
            {
                Name = s.Name,
                FilePath = s.FilePath,
                SheetName = s.SelectedSheetName!,
                ColumnTypeOverrides = s.TypeOverrides.Count > 0
                    ? new Dictionary<string, ColumnType>(s.TypeOverrides, StringComparer.OrdinalIgnoreCase)
                    : null,
            })
            .ToList();

    /// <summary>Rehydrates the Data Sources tab from a saved project: re-reads each workbook/sheet
    /// and re-applies any saved column type overrides. A source whose file has moved or is missing
    /// surfaces its own <see cref="DataSourceEntry.LoadError"/> rather than aborting the whole load
    /// — unless <paramref name="resolveMissingFile"/> is supplied, in which case it's called with
    /// the failing definition for a chance to supply a replacement path (e.g. via a file-picker
    /// prompt in <c>MainViewModel.OpenProject</c>) before giving up on that source.</summary>
    public void LoadFrom(
        IReadOnlyList<DataSourceDefinition> definitions,
        Func<DataSourceDefinition, string?>? resolveMissingFile = null)
    {
        _suppressSourceDataChanged = true;
        try
        {
            LoadSourcesFrom(definitions, resolveMissingFile);
        }
        finally
        {
            _suppressSourceDataChanged = false;
        }

        RaiseSourceDataChanged();
    }

    private void LoadSourcesFrom(
        IReadOnlyList<DataSourceDefinition> definitions,
        Func<DataSourceDefinition, string?>? resolveMissingFile)
    {
        // A Reset (from Clear) carries no OldItems, so unsubscribe before wiping the list rather
        // than leaving handlers attached to discarded entries.
        foreach (var entry in Sources)
        {
            entry.PropertyChanged -= OnSourceEntryPropertyChanged;
            entry.ColumnTypesChanged -= OnSourceColumnTypesChanged;
        }

        Sources.Clear();

        foreach (var definition in definitions)
        {
            var entry = new DataSourceEntry { Name = definition.Name, FilePath = definition.FilePath };
            TryLoadSheet(entry, definition.SheetName);

            if (entry.LoadError is not null && resolveMissingFile is not null)
            {
                var replacementPath = resolveMissingFile(definition);
                if (replacementPath is not null)
                {
                    entry.FilePath = replacementPath;
                    entry.LoadError = null;
                    entry.AvailableSheets.Clear();
                    TryLoadSheet(entry, definition.SheetName);
                }
            }

            // Projects hold only the user's overrides, but ones saved before that held every
            // column's type. Either way, only saved types that differ from what's inferred now are
            // kept as overrides (and survive a later reload or "Replace…"), so an older project
            // opens as it always did.
            entry.SetTypeOverrides(definition.ColumnTypeOverrides);

            Sources.Add(entry);
        }

        SelectedSource = Sources.FirstOrDefault();
    }

    private static void TryLoadSheet(DataSourceEntry entry, string sheetName)
    {
        try
        {
            foreach (var name in ExcelDataSourceLoader.GetSheetNames(entry.FilePath))
            {
                entry.AvailableSheets.Add(name);
            }

            entry.SelectedSheetName = sheetName;
            entry.Load(); // see ReplaceFile for why this can't rely solely on the property-changed hook
        }
        catch (Exception ex)
        {
            entry.LoadError = ex.Message;
        }
    }
}
