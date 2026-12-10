using System.Windows;
using System.Windows.Controls;
using Sheeter.App.ViewModels;

namespace Sheeter.App.Views;

public partial class DataSourcesView : UserControl
{
    public DataSourcesView()
    {
        InitializeComponent();
    }

    // Each preview column's header shows its name with a picker for its type underneath. The
    // binding fix still applies: the header only changes what's displayed above the cells.
    private void PreviewGrid_AutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        DataGridPreviewBehavior.FixDottedColumnBinding(e);

        if (DataContext is DataSourcesViewModel { SelectedSource: { } source }
            && source.FindColumn(e.PropertyName) is { } column)
        {
            e.Column.Header = column;
            e.Column.HeaderTemplate = (DataTemplate)FindResource("ColumnTypeHeaderTemplate");
            // Sorting from a header that holds a picker is too easy to do by accident.
            e.Column.CanUserSort = false;
        }
    }
}
