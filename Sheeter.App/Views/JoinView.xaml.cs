using System.Windows.Controls;

namespace Sheeter.App.Views;

public partial class JoinView : UserControl
{
    public JoinView()
    {
        InitializeComponent();
    }

    private void PreviewGrid_AutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e) =>
        DataGridPreviewBehavior.FixDottedColumnBinding(e);
}
