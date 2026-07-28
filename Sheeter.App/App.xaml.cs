using System.Linq;
using System.Windows;
using Sheeter.App.ViewModels;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Email;

namespace Sheeter.App;

/// <summary>
/// Interaction logic for App.xaml. Composes the one <see cref="ActionRegistry"/> instance for the
/// process here, registering each built-in action type against it — the registry itself stays a
/// plain instance class so tests can build their own with fakes.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var actionRegistry = new ActionRegistry();
        actionRegistry.Register(new ActionTypeRegistration
        {
            TypeId = EmailMergeAction.RegisteredTypeId,
            ConfigType = typeof(EmailActionConfig),
            CreateAction = config => new EmailMergeAction((EmailActionConfig)config),
        });

        var mainViewModel = new MainViewModel(actionRegistry);
        ApplyStartupArgs(mainViewModel, e.Args);

        var mainWindow = new MainWindow { DataContext = mainViewModel };
        mainWindow.Show();
    }

    /// <summary>
    /// Lets command-line args open a project or add spreadsheets without touching a file dialog —
    /// e.g. <c>Sheeter.App project.sheeter.json</c> or <c>Sheeter.App a.xlsx b.xlsx</c>. A
    /// <c>.sheeter.json</c> path opens that project (only the first one given is used); every
    /// other path is added as a spreadsheet data source, in the order given.
    /// </summary>
    private static void ApplyStartupArgs(MainViewModel mainViewModel, string[] args)
    {
        var projectPath = args.FirstOrDefault(a => a.EndsWith(".sheeter.json", StringComparison.OrdinalIgnoreCase));
        if (projectPath is not null)
        {
            mainViewModel.OpenProjectFromFile(projectPath, MainViewModel.PromptForReplacementFile);
            return;
        }

        foreach (var path in args)
        {
            mainViewModel.DataSources.AddDataSource(path);
        }
    }
}
