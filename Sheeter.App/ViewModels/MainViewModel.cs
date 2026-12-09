using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Sheeter.App.FileAssociation;
using Sheeter.Core.Actions;
using Sheeter.Core.Projects;

namespace Sheeter.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private const string ProjectFileFilter = "Sheeter Project (*.shtr)|*.shtr";
    private const string ProjectFileExtension = "shtr";
    private static readonly TimeSpan SavedMessageDuration = TimeSpan.FromSeconds(2.5);

    private readonly ActionRegistry _actionRegistry;
    private DispatcherTimer? _savedMessageTimer;

    /// <summary>The directory a project was last saved to or opened from — falls back on this
    /// when there's no currently-open project to anchor "Save As"/"Open" dialogs to.</summary>
    private string? _lastProjectDirectory;

    public DataSourcesViewModel DataSources { get; }
    public JoinViewModel Join { get; }
    public FilterViewModel Filter { get; }
    public ActionsViewModel Actions { get; }

    /// <summary>The file the currently-open project was loaded from or last saved to, or
    /// <c>null</c> for a project that's never been saved yet — this is what makes "Save" write
    /// straight back to that file instead of always prompting like "Save As" does.</summary>
    [ObservableProperty]
    private string? _currentProjectPath;

    [ObservableProperty]
    private string? _error;

    /// <summary>Set briefly after a successful save and cleared automatically — a toolbar
    /// confirmation that the save actually happened, distinct from <see cref="Error"/>.</summary>
    [ObservableProperty]
    private string? _savedMessage;

    /// <summary>"Sheeter 1.2.3" — the version is what an update check compares against, so it's
    /// shown where it's easy to read off.</summary>
    public string WindowTitle { get; } = $"Sheeter {AppVersion.Current}";

    public MainViewModel(ActionRegistry actionRegistry)
    {
        _actionRegistry = actionRegistry;
        DataSources = new DataSourcesViewModel();
        Join = new JoinViewModel(DataSources);
        Filter = new FilterViewModel(Join);
        Actions = new ActionsViewModel(Join, Filter, actionRegistry);
    }

    /// <summary>Saves to the current project's file, or prompts via <see cref="SaveProjectAs"/>
    /// when there isn't one yet (never saved, or opened read-only from... there's no read-only
    /// concept here, just "not saved yet").</summary>
    [RelayCommand]
    private void SaveProject()
    {
        if (CurrentProjectPath is not null)
        {
            SaveProjectToFile(CurrentProjectPath);
        }
        else
        {
            SaveProjectAs();
        }
    }

    [RelayCommand]
    private void SaveProjectAs()
    {
        var dialog = new SaveFileDialog
        {
            Filter = ProjectFileFilter,
            DefaultExt = ProjectFileExtension,
            InitialDirectory = CurrentProjectPath is not null ? Path.GetDirectoryName(CurrentProjectPath) : _lastProjectDirectory,
        };
        if (CurrentProjectPath is not null)
        {
            dialog.FileName = Path.GetFileName(CurrentProjectPath);
        }

        if (dialog.ShowDialog() == true)
        {
            SaveProjectToFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void OpenProject()
    {
        var dialog = new OpenFileDialog
        {
            Filter = ProjectFileFilter,
            InitialDirectory = CurrentProjectPath is not null ? Path.GetDirectoryName(CurrentProjectPath) : _lastProjectDirectory,
        };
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
            InitialDirectory = Path.GetDirectoryName(definition.FilePath),
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    /// <summary>Saves to an explicit path — split out from <see cref="SaveProject"/>/<see cref="SaveProjectAs"/>
    /// so a path supplied on the command line (see <c>App.xaml.cs</c>) doesn't need a dialog.</summary>
    public void SaveProjectToFile(string filePath)
    {
        Error = null;
        SavedMessage = null;

        var project = new SheeterProject
        {
            DataSources = DataSources.BuildDefinitions(),
            Join = Join.BuildDefinition(),
            Filter = Filter.BuildFilterGroup(),
            Actions = Actions.BuildActionEntries(),
        };

        try
        {
            var json = ProjectSerializer.Serialize(project, _actionRegistry);
            File.WriteAllText(filePath, json);
            CurrentProjectPath = filePath;
            _lastProjectDirectory = Path.GetDirectoryName(filePath);
            ShowConfirmation("Saved");
        }
        catch (Exception ex) when (ex is ProjectException or IOException)
        {
            Error = $"Failed to save project: {ex.Message}";
        }
    }

    /// <summary>Registers <c>.shtr</c> with this app regardless of whether the user previously
    /// declined the startup prompt (see <c>App.xaml.cs</c>) — this is the "I changed my mind"
    /// path, always available from the Project menu.</summary>
    [RelayCommand]
    private void RegisterFileAssociation()
    {
        try
        {
            FileAssociationService.Register();
            ShowConfirmation(".shtr files are now associated with Sheeter");
        }
        catch (Exception ex)
        {
            Error = $"Failed to register the .shtr file association: {ex.Message}";
        }
    }

    /// <summary>Shows a brief green confirmation message next to the Project menu, auto-cleared
    /// after <see cref="SavedMessageDuration"/> — used for both "Saved" and file-association
    /// confirmations rather than each needing its own transient-message property.</summary>
    private void ShowConfirmation(string message)
    {
        SavedMessage = message;

        _savedMessageTimer?.Stop();
        _savedMessageTimer = new DispatcherTimer { Interval = SavedMessageDuration };
        _savedMessageTimer.Tick += (_, _) =>
        {
            SavedMessage = null;
            _savedMessageTimer!.Stop();
        };
        _savedMessageTimer.Start();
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
        SavedMessage = null;

        try
        {
            var json = File.ReadAllText(filePath);
            var project = ProjectSerializer.Deserialize(json, _actionRegistry);

            DataSources.LoadFrom(project.DataSources, resolveMissingFile);
            Join.LoadFrom(project.Join);
            Filter.LoadFrom(project.Filter);
            Actions.LoadFrom(project.Actions);

            CurrentProjectPath = filePath;
            _lastProjectDirectory = Path.GetDirectoryName(filePath);
        }
        catch (Exception ex) when (ex is ProjectException or IOException)
        {
            Error = $"Failed to open project: {ex.Message}";
        }
    }
}
