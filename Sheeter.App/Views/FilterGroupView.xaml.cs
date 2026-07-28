using System.Windows.Controls;

namespace Sheeter.App.Views;

/// <summary>Interaction logic for FilterGroupView.xaml — renders one <c>FilterGroupViewModel</c>
/// node; its own <c>Subgroups</c> ItemsControl instantiates this same view recursively.</summary>
public partial class FilterGroupView : UserControl
{
    public FilterGroupView()
    {
        InitializeComponent();
    }
}
