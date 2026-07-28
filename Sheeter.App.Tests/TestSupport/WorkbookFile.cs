using System.IO;
using ClosedXML.Excel;

namespace Sheeter.App.Tests.TestSupport;

/// <summary>
/// A temp <c>.xlsx</c> file cleaned up on <see cref="Dispose"/> — the same per-test-class
/// temp-file convention used by <c>Sheeter.Core.Tests/DataSources/ExcelDataSourceLoaderTests.cs</c>,
/// promoted here so the view-model tests (which drive real <c>DataSourcesViewModel</c> loads
/// rather than calling <c>ExcelDataSourceLoader</c> directly) can share it.
/// </summary>
public sealed class WorkbookFile : IDisposable
{
    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"sheeter-app-test-{Guid.NewGuid():N}.xlsx");

    public WorkbookFile(Action<IXLWorksheet> populate, string sheetName = "Sheet1")
    {
        using var workbook = new XLWorkbook();
        populate(workbook.Worksheets.Add(sheetName));
        workbook.SaveAs(Path);
    }

    public void Dispose()
    {
        if (File.Exists(Path))
        {
            File.Delete(Path);
        }
    }
}
