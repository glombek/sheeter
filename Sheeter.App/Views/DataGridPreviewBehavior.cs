using System.Windows.Controls;
using System.Windows.Data;

namespace Sheeter.App.Views;

/// <summary>
/// Preview grids bind to a <see cref="System.Data.DataTable"/> built from merged column names,
/// which are always qualified as "SourceName.ColumnName" (see JoinEngine). WPF's default
/// auto-generated-column binding treats "." as a property-path separator rather than a literal
/// character, so those columns would otherwise bind to a nonexistent nested property and render
/// blank. Rebinding with indexer syntax ("[SourceName.ColumnName]") keeps the whole name literal.
/// </summary>
public static class DataGridPreviewBehavior
{
    public static void FixDottedColumnBinding(DataGridAutoGeneratingColumnEventArgs e)
    {
        if (e.Column is DataGridBoundColumn boundColumn)
        {
            boundColumn.Binding = new Binding($"[{e.PropertyName}]");
        }

        e.Column.Header = EscapeAccessKeyMnemonic(e.PropertyName);
    }

    /// <summary>
    /// DataGridColumnHeader's default template renders its Content through an AccessText-style
    /// presenter, which treats a lone "_" as an access-key mnemonic and swallows the character
    /// (e.g. a column literally named "First_name" displays as "Firstname"). Doubling every "_"
    /// is the standard WPF escape for a literal underscore.
    /// </summary>
    private static string EscapeAccessKeyMnemonic(string text) => text.Replace("_", "__");
}
