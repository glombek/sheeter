using Sheeter.Core.Actions;

namespace Sheeter.App.ViewModels;

public class MainViewModel
{
    public DataSourcesViewModel DataSources { get; }
    public JoinViewModel Join { get; }
    public FilterViewModel Filter { get; }
    public EmailActionViewModel EmailAction { get; }

    public MainViewModel(ActionRegistry actionRegistry)
    {
        DataSources = new DataSourcesViewModel();
        Join = new JoinViewModel(DataSources);
        Filter = new FilterViewModel(Join);
        EmailAction = new EmailActionViewModel(Filter, actionRegistry);
    }
}
