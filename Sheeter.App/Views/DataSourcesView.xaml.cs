using System.Windows.Controls;

namespace Sheeter.App.Views;

public partial class DataSourcesView : UserControl
{
    public DataSourcesView()
    {
        InitializeComponent();
    }

    private void PreviewGrid_AutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e) =>
        DataGridPreviewBehavior.FixDottedColumnBinding(e);
}
