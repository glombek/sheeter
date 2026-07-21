using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Sheeter.App.Models;
using Sheeter.Core.DataSources;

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

        var entry = new DataSourceEntry
        {
            Name = Path.GetFileNameWithoutExtension(dialog.FileName),
            FilePath = dialog.FileName,
        };

        try
        {
            foreach (var sheetName in ExcelDataSourceLoader.GetSheetNames(dialog.FileName))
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

        if (entry.SelectedSheetName is not null)
        {
            entry.Load();
        }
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
    private void LoadSheet(DataSourceEntry? entry) => entry?.Load();
}
