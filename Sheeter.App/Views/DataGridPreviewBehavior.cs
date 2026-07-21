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
    }
}
