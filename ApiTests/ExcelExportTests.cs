using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using QueryTree.Managers;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests;


// The spreadsheet written by ConvertManager (Export Excel and scheduled emails): typed cells.
public class ExcelExportTests
{
    private static Dictionary<string, Cell> Export(params object[] row)
    {
        var data = new QueryResponse();
        for (var i = 0; i < row.Length; i++) data.Columns.Add("c" + i);
        data.Rows.Add(row.Select(r => r).ToList());
        var bytes = new ConvertManager().ToExcel(data);
        using var stream = new MemoryStream(bytes);
        using var doc = SpreadsheetDocument.Open(stream, false);
        var sheet = doc.WorkbookPart!.WorksheetParts.First().Worksheet;
        return sheet.Descendants<Cell>().Where(c => c.CellReference.Value.EndsWith('2'))
            .ToDictionary(c => c.CellReference.Value, c => (Cell)c.CloneNode(true));
    }

    private static bool IsNumber(Cell c) =>
        c.DataType == null || c.DataType.Value == CellValues.Number;

    [Fact]
    public void EveryNumericType_IsANumberCell()
    {
        var cells = Export((short)3, 7, 8L, 1.5f, 2.25d, 189.00m, (byte)1);
        foreach (var cell in cells.Values) Assert.True(IsNumber(cell), cell.CellReference!.Value);
        Assert.Equal("189", cells["F2"].CellValue!.Text);
        Assert.Equal("2.25", cells["E2"].CellValue!.Text);
    }

    [Fact]
    public void NumbersBeyondFifteenDigits_StayExactAsText()
    {
        var cells = Export(123456789012345L, 1234567890123456789L, 12345678901234.5m, 1.2345678901234567890m);
        Assert.True(IsNumber(cells["A2"]));
        Assert.Equal(CellValues.String, cells["B2"].DataType!.Value);
        Assert.Equal("1234567890123456789", cells["B2"].CellValue!.Text);
        Assert.True(IsNumber(cells["C2"]));
        Assert.Equal(CellValues.String, cells["D2"].DataType!.Value);
    }

    [Fact]
    public void DatesAndTimes_AreNumberCellsWithDateStyles()
    {
        var cells = Export(new DateTime(2025, 3, 9, 12, 0, 0), new DateOnly(2025, 3, 9), new TimeOnly(18, 0), "text", true);
        Assert.True(IsNumber(cells["A2"]));
        Assert.Equal("45725.5", cells["A2"].CellValue!.Text);
        Assert.Equal("45725", cells["B2"].CellValue!.Text);
        Assert.NotEqual(cells["A2"].StyleIndex!.Value, cells["B2"].StyleIndex!.Value);
        Assert.Equal("0.75", cells["C2"].CellValue!.Text);
        Assert.NotNull(cells["C2"].StyleIndex);
        Assert.Equal(CellValues.String, cells["D2"].DataType!.Value);
        Assert.Equal(CellValues.Boolean, cells["E2"].DataType!.Value);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("tr-TR")]
    [InlineData("fr-FR")]
    public void Result_DoesNotDependOnServerCulture(string culture)
    {
        var saved = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
            var cells = Export(1234.5d, 189.25m, new DateTime(2025, 3, 9, 12, 0, 0), new DateOnly(2025, 3, 9));
            Assert.Equal("1234.5", cells["A2"].CellValue!.Text);
            Assert.Equal("189.25", cells["B2"].CellValue!.Text);
            Assert.Equal("45725.5", cells["C2"].CellValue!.Text);
            Assert.Equal("45725", cells["D2"].CellValue!.Text);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = saved;
        }
    }
}
