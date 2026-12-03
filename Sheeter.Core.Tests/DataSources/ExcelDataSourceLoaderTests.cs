using ClosedXML.Excel;
using Sheeter.Core.DataSources;
using Sheeter.Core.Model;
using Xunit;

namespace Sheeter.Core.Tests.DataSources;

public class ExcelDataSourceLoaderTests : IDisposable
{
    private readonly string _filePath = Path.Combine(Path.GetTempPath(), $"sheeter-test-{Guid.NewGuid():N}.xlsx");

    public void Dispose()
    {
        if (File.Exists(_filePath))
        {
            File.Delete(_filePath);
        }
    }

    private void WriteWorkbook(Action<IXLWorksheet> populate)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Sheet1");
        populate(sheet);
        workbook.SaveAs(_filePath);
    }

    [Fact]
    public void GetSheetNames_ReturnsAllWorksheetNamesInOrder()
    {
        using (var workbook = new XLWorkbook())
        {
            workbook.Worksheets.Add("Sheet1");
            workbook.Worksheets.Add("Sheet2");
            workbook.Worksheets.Add("Orders");
            workbook.SaveAs(_filePath);
        }

        var sheetNames = ExcelDataSourceLoader.GetSheetNames(_filePath);

        Assert.Equal(["Sheet1", "Sheet2", "Orders"], sheetNames);
    }

    [Fact]
    public void Load_InfersNumberColumn_EvenWhenStoredAsText()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(1, 2).Value = "Amount";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).SetValue("100"); // text-formatted number
            sheet.Cell(3, 1).Value = 2;
            sheet.Cell(3, 2).SetValue("200.5");
        });

        var dataSource = ExcelDataSourceLoader.Load(_filePath, "Sheet1", "Orders");

        var amountColumn = dataSource.Columns.Single(c => c.Name == "Amount");
        Assert.Equal(ColumnType.Number, amountColumn.Type);
        Assert.Equal(100.0, dataSource.Rows[0]["Amount"]);
        Assert.Equal(200.5, dataSource.Rows[1]["Amount"]);
    }

    [Fact]
    public void Load_FlagsColumnsWithMixedValues()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(1, 2).Value = "Amount";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = 100;
            sheet.Cell(3, 1).Value = 2;
            sheet.Cell(3, 2).SetValue("n/a");
        });

        var dataSource = ExcelDataSourceLoader.Load(_filePath, "Sheet1", "Orders");

        var amount = dataSource.Columns.Single(c => c.Name == "Amount");
        Assert.Equal(ColumnType.String, amount.Type);
        Assert.True(amount.HasMixedValues);
        Assert.False(dataSource.Columns.Single(c => c.Name == "Id").HasMixedValues);
    }

    [Fact]
    public void Load_InfersDateColumn_EvenWhenStoredAsText()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(1, 2).Value = "SignupDate";
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).SetValue("2024-01-15");
            sheet.Cell(3, 1).Value = 2;
            sheet.Cell(3, 2).SetValue("2024-02-20");
        });

        var dataSource = ExcelDataSourceLoader.Load(_filePath, "Sheet1", "Customers");

        var dateColumn = dataSource.Columns.Single(c => c.Name == "SignupDate");
        Assert.Equal(ColumnType.Date, dateColumn.Type);
        Assert.Equal(new DateTime(2024, 1, 15), dataSource.Rows[0]["SignupDate"]);
    }

    [Fact]
    public void Load_BlankHeader_GetsPositionalName()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "Id";
            sheet.Cell(2, 1).Value = 1;
        });

        var dataSource = ExcelDataSourceLoader.Load(_filePath, "Sheet1", "Source");

        Assert.Single(dataSource.Columns);
        Assert.Equal("Id", dataSource.Columns[0].Name);
    }

    [Fact]
    public void Load_DuplicateHeaderNames_AreDisambiguated()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "Status";
            sheet.Cell(1, 2).Value = "Status";
            sheet.Cell(2, 1).Value = "A";
            sheet.Cell(2, 2).Value = "B";
        });

        var dataSource = ExcelDataSourceLoader.Load(_filePath, "Sheet1", "Source");

        Assert.Equal(["Status", "Status_2"], dataSource.Columns.Select(c => c.Name));
    }

    [Fact]
    public void Load_MixedTextAndNumberColumn_InfersString()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "Value";
            sheet.Cell(2, 1).SetValue("100");
            sheet.Cell(3, 1).SetValue("N/A");
        });

        var dataSource = ExcelDataSourceLoader.Load(_filePath, "Sheet1", "Source");

        Assert.Equal(ColumnType.String, dataSource.Columns[0].Type);
    }
}
