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

        var mainWindow = new MainWindow { DataContext = new MainViewModel(actionRegistry) };
        mainWindow.Show();
    }
}
