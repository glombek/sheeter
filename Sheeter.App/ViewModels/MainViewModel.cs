using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Sheeter.Core.Actions;
using Sheeter.Core.Projects;

namespace Sheeter.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private const string ProjectFileFilter = "Sheeter Project (*.sheeter.json)|*.sheeter.json";

    private readonly ActionRegistry _actionRegistry;

    public DataSourcesViewModel DataSources { get; }
    public JoinViewModel Join { get; }
    public FilterViewModel Filter { get; }
    public EmailActionViewModel EmailAction { get; }

    [ObservableProperty]
    private string? _error;

    public MainViewModel(ActionRegistry actionRegistry)
    {
        _actionRegistry = actionRegistry;
        DataSources = new DataSourcesViewModel();
        Join = new JoinViewModel(DataSources);
        Filter = new FilterViewModel(Join);
        EmailAction = new EmailActionViewModel(Filter, actionRegistry);
    }

    [RelayCommand]
    private void SaveProject()
    {
        var dialog = new SaveFileDialog { Filter = ProjectFileFilter };
        if (dialog.ShowDialog() == true)
        {
            SaveProjectToFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void OpenProject()
    {
        var dialog = new OpenFileDialog { Filter = ProjectFileFilter };
        if (dialog.ShowDialog() == true)
        {
            OpenProjectFromFile(dialog.FileName, PromptForReplacementFile);
        }
    }

    /// <summary>Prompts the user to locate a moved/renamed/deleted spreadsheet referenced by a
    /// saved project, so Open Project can recover instead of leaving that source permanently
    /// broken. Returns the chosen path, or <c>null</c> if the user cancels (the source is then
    /// left with its <see cref="Models.DataSourceEntry.LoadError"/> set, same as today). Public so
    /// <c>App.xaml.cs</c> can wire the same recovery UX for a project opened via command-line arg.</summary>
    public static string? PromptForReplacementFile(DataSourceDefinition definition)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            Title = $"Locate '{definition.Name}' ({definition.FilePath})",
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    /// <summary>Saves to an explicit path — split out from <see cref="SaveProject"/> so a path
    /// supplied on the command line (see <c>App.xaml.cs</c>) doesn't need a dialog.</summary>
    public void SaveProjectToFile(string filePath)
    {
        Error = null;

        var project = new SheeterProject
        {
            DataSources = DataSources.BuildDefinitions(),
            Join = Join.BuildDefinition(),
            Filter = Filter.BuildFilterGroup(),
            Actions = EmailAction.BuildActionEntries(),
        };

        try
        {
            var json = ProjectSerializer.Serialize(project, _actionRegistry);
            File.WriteAllText(filePath, json);
        }
        catch (Exception ex) when (ex is ProjectException or IOException)
        {
            Error = $"Failed to save project: {ex.Message}";
        }
    }

    /// <summary>Opens an explicit path — split out from <see cref="OpenProject"/> so a path
    /// supplied on the command line (see <c>App.xaml.cs</c>) doesn't need a dialog.
    /// <paramref name="resolveMissingFile"/> lets the caller offer to relocate a moved/deleted
    /// spreadsheet (see <see cref="DataSourcesViewModel.LoadFrom"/>) — it runs before
    /// <see cref="Join"/>/<see cref="Filter"/> rehydrate, so a successfully relocated source
    /// flows straight through to a working join/filter preview with no further wiring needed.</summary>
    public void OpenProjectFromFile(string filePath, Func<DataSourceDefinition, string?>? resolveMissingFile = null)
    {
        Error = null;

        try
        {
            var json = File.ReadAllText(filePath);
            var project = ProjectSerializer.Deserialize(json, _actionRegistry);

            DataSources.LoadFrom(project.DataSources, resolveMissingFile);
            Join.LoadFrom(project.Join);
            Filter.LoadFrom(project.Filter);
            EmailAction.LoadFrom(project.Actions);
        }
        catch (Exception ex) when (ex is ProjectException or IOException)
        {
            Error = $"Failed to open project: {ex.Message}";
        }
    }
}
