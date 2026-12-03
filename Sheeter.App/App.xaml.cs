using System.Linq;
using System.Net.Http;
using System.Windows;
using Sheeter.App.FileAssociation;
using Sheeter.App.ViewModels;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Email;
using Sheeter.Core.Actions.Export;
using Sheeter.Core.Actions.Webhook;

namespace Sheeter.App;

/// <summary>
/// Interaction logic for App.xaml. Composes the one <see cref="ActionRegistry"/> instance for the
/// process here, registering each built-in action type against it — the registry itself stays a
/// plain instance class so tests can build their own with fakes.
/// </summary>
public partial class App : Application
{
    /// <summary>Shared by every webhook run so connections are reused rather than exhausted.</summary>
    private static readonly HttpClient WebhookHttpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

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
        actionRegistry.Register(new ActionTypeRegistration
        {
            TypeId = SpreadsheetExportAction.RegisteredTypeId,
            ConfigType = typeof(SpreadsheetExportActionConfig),
            CreateAction = config => new SpreadsheetExportAction((SpreadsheetExportActionConfig)config),
        });
        actionRegistry.Register(new ActionTypeRegistration
        {
            TypeId = WebhookMergeAction.RegisteredTypeId,
            ConfigType = typeof(WebhookActionConfig),
            CreateAction = config => new WebhookMergeAction((WebhookActionConfig)config, WebhookHttpClient),
        });

        var mainViewModel = new MainViewModel(actionRegistry);
        ApplyStartupArgs(mainViewModel, e.Args);

        var mainWindow = new MainWindow { DataContext = mainViewModel };
        mainWindow.Show();

        PromptForFileAssociationIfNeeded(mainWindow);
    }

    /// <summary>
    /// Lets command-line args open a project or add spreadsheets without touching a file dialog —
    /// e.g. <c>Sheeter.App project.shtr</c> or <c>Sheeter.App a.xlsx b.xlsx</c>. A <c>.shtr</c>
    /// path opens that project (only the first one given is used); every other path is added as a
    /// spreadsheet data source, in the order given. This is also what a double-clicked <c>.shtr</c>
    /// file goes through once it's associated with this app (see <see cref="FileAssociationService"/>).
    /// </summary>
    private static void ApplyStartupArgs(MainViewModel mainViewModel, string[] args)
    {
        var projectPath = args.FirstOrDefault(a => a.EndsWith(".shtr", StringComparison.OrdinalIgnoreCase));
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

    /// <summary>Asks, at most once (see <see cref="AppSettingsStore"/>), whether to associate
    /// <c>.shtr</c> project files with this app so they can be double-clicked open in Explorer —
    /// skipped entirely once already associated, or once the user has picked "Don't Ask Again"
    /// before. There's also an explicit "Register .shtr files with Sheeter" Project menu item
    /// (<c>MainViewModel.RegisterFileAssociationCommand</c>) for registering later regardless of
    /// a past decline.</summary>
    private static void PromptForFileAssociationIfNeeded(Window owner)
    {
        if (FileAssociationService.IsAssociatedWithThisApp())
        {
            return;
        }

        var settings = AppSettingsStore.Load();
        if (settings.DeclinedFileAssociationPrompt)
        {
            return;
        }

        var prompt = new FileAssociationPromptWindow { Owner = owner };
        prompt.ShowDialog();

        switch (prompt.Result)
        {
            case FileAssociationPromptResult.Associate:
                FileAssociationService.Register();
                break;
            case FileAssociationPromptResult.DontAskAgain:
                settings.DeclinedFileAssociationPrompt = true;
                AppSettingsStore.Save(settings);
                break;
            case FileAssociationPromptResult.NotNow:
            default:
                break;
        }
    }
}
