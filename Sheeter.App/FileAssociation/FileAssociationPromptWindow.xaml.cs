using System.Windows;

namespace Sheeter.App.FileAssociation;

public enum FileAssociationPromptResult
{
    /// <summary>Register the association now.</summary>
    Associate,

    /// <summary>Skip for now — ask again on a future launch (default if the window is closed
    /// without picking a button, e.g. Alt+F4).</summary>
    NotNow,

    /// <summary>Skip and remember not to ask again (see <see cref="AppSettingsStore"/>).</summary>
    DontAskAgain,
}

/// <summary>Interaction logic for FileAssociationPromptWindow.xaml — a plain <see cref="MessageBox"/>
/// only offers fixed Yes/No/Cancel wording, so this is a small custom dialog to get "Not Now" vs
/// "Don't Ask Again" as distinct, correctly-labeled choices.</summary>
public partial class FileAssociationPromptWindow : Window
{
    public FileAssociationPromptResult Result { get; private set; } = FileAssociationPromptResult.NotNow;

    public FileAssociationPromptWindow()
    {
        InitializeComponent();
    }

    private void Associate_Click(object sender, RoutedEventArgs e)
    {
        Result = FileAssociationPromptResult.Associate;
        DialogResult = true;
    }

    private void NotNow_Click(object sender, RoutedEventArgs e)
    {
        Result = FileAssociationPromptResult.NotNow;
        DialogResult = true;
    }

    private void DontAskAgain_Click(object sender, RoutedEventArgs e)
    {
        Result = FileAssociationPromptResult.DontAskAgain;
        DialogResult = true;
    }
}
