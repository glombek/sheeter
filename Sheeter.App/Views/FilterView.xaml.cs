using System.Windows.Controls;

namespace Sheeter.App.Views;

public partial class FilterView : UserControl
{
    public FilterView()
    {
        InitializeComponent();
    }

    private void PreviewGrid_AutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e) =>
        DataGridPreviewBehavior.FixDottedColumnBinding(e);
}
