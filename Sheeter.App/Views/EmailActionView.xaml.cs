using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Sheeter.App.ViewModels;

namespace Sheeter.App.Views;

public partial class EmailActionView : UserControl
{
    public EmailActionView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    // WebBrowser has no dependency property to bind HTML content to, so the rendered body is
    // pushed in via NavigateToString whenever the view model's preview changes.
    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is EmailActionViewModel oldViewModel)
        {
            oldViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (e.NewValue is EmailActionViewModel newViewModel)
        {
            newViewModel.PropertyChanged += OnViewModelPropertyChanged;
            UpdateBodyPreview(newViewModel.RenderedBodyPreview);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EmailActionViewModel.RenderedBodyPreview) && sender is EmailActionViewModel viewModel)
        {
            UpdateBodyPreview(viewModel.RenderedBodyPreview);
        }
    }

    private void UpdateBodyPreview(string? html) =>
        BodyPreviewBrowser.NavigateToString(string.IsNullOrEmpty(html) ? "<html></html>" : html);
}
