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

    [RelayCommand]
    private void AddDataSource()
    {
        var dialog = new OpenFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx" };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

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
    /// surfaces its own <see cref="DataSourceEntry.LoadError"/> rather than aborting the whole load.</summary>
    public void LoadFrom(IReadOnlyList<DataSourceDefinition> definitions)
    {
        Sources.Clear();

        foreach (var definition in definitions)
        {
            var entry = new DataSourceEntry { Name = definition.Name, FilePath = definition.FilePath };

            try
            {
                foreach (var sheetName in ExcelDataSourceLoader.GetSheetNames(definition.FilePath))
                {
                    entry.AvailableSheets.Add(sheetName);
                }

                entry.SelectedSheetName = definition.SheetName;
            }
            catch (Exception ex)
            {
                entry.LoadError = ex.Message;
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
}
