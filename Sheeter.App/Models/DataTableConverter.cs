using System.Data;
using Sheeter.Core.Model;

namespace Sheeter.App.Models;

/// <summary>
/// Converts merged/loaded rows into a <see cref="DataTable"/> so a WPF <c>DataGrid</c> can display
/// dynamic, per-source columns without hand-generating grid columns for each shape of data.
/// </summary>
public static class DataTableConverter
{
    public static DataTable Build(
        IReadOnlyList<ColumnInfo> columns,
        int rowCount,
        Func<int, string, object?> getValue,
        int maxRows = 200)
    {
        var table = new DataTable();
        foreach (var column in columns)
        {
            table.Columns.Add(column.Name, typeof(object));
        }

        var take = Math.Min(rowCount, maxRows);
        for (var i = 0; i < take; i++)
        {
            var dataRow = table.NewRow();
            foreach (var column in columns)
            {
                dataRow[column.Name] = getValue(i, column.Name) ?? DBNull.Value;
            }

            table.Rows.Add(dataRow);
        }

        return table;
    }
}
