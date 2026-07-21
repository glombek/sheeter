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

    public void Load()
    {
        if (string.IsNullOrWhiteSpace(SelectedSheetName))
        {
            LoadError = "Select a sheet first.";
            return;
        }

        try
        {
            var loaded = ExcelDataSourceLoader.Load(FilePath, SelectedSheetName, Name);
            DataSource = loaded;
            PreviewTable = DataTableConverter.Build(
                loaded.Columns,
                loaded.Rows.Count,
                (i, field) => loaded.Rows[i].TryGetValue(field, out var value) ? value : null);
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
