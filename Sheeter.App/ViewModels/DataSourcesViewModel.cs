using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Sheeter.App.Models;
using Sheeter.Core.DataSources;
using Sheeter.Core.Projects;

namespace Sheeter.App.ViewModels;

public partial class DataSourcesViewModel : ObservableObject
{
    public ObservableCollection<DataSourceEntry> Sources { get; } = [];

    [ObservableProperty]
    private DataSourceEntry? _selectedSource;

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
            entry.DataSource = null;
            entry.PreviewTable = null;
        }
    }

    /// <summary>Captures every loaded source as a re-openable reference (file/sheet + any column
    /// type overrides) — the rows themselves are re-read from disk on load, never saved.</summary>
    public IReadOnlyList<DataSourceDefinition> BuildDefinitions() =>
        Sources
            .Where(s => s.DataSource is not null)
            .Select(s => new DataSourceDefinition
            {
                Name = s.Name,
                FilePath = s.FilePath,
                SheetName = s.SelectedSheetName!,
                ColumnTypeOverrides = s.DataSource!.Columns.ToDictionary(c => c.Name, c => c.Type),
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

            if (definition.ColumnTypeOverrides is not null && entry.DataSource is not null)
            {
                foreach (var column in entry.DataSource.Columns)
                {
                    if (definition.ColumnTypeOverrides.TryGetValue(column.Name, out var type))
                    {
                        column.Type = type;
                    }
                }
            }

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
