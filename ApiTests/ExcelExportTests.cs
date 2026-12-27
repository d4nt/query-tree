using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using QueryTree.Managers;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests;

// The spreadsheet written by ConvertManager (Export Excel and scheduled emails): typed cells.
public class ExcelExportTests
{
    // Built-in Excel number formats
    private const uint DateFormat = 14, TimeFormat = 21, DateTimeFormat = 22;

    private sealed record Sheet(Dictionary<string, Cell> Cells, Dictionary<uint, double> Widths, List<CellFormat> Formats)
    {
        public Cell this[string address] => Cells[address];

        public void AssertNumber(string address, string value, uint? format = null)
        {
            var cell = Cells[address];
            Assert.True(cell.DataType == null || cell.DataType.Value == CellValues.Number, address);
            Assert.Equal(value, cell.CellValue!.Text);
            Assert.Equal(format ?? 0, FormatOf(cell));
        }

        public void AssertText(string address, string value)
        {
            var cell = Cells[address];
            Assert.Equal(CellValues.String, cell.DataType!.Value);
            Assert.Equal(value, cell.CellValue!.Text);
            Assert.Equal(0u, FormatOf(cell));
        }

        private uint FormatOf(Cell cell) => Formats[(int)(cell.StyleIndex?.Value ?? 0)].NumberFormatId!.Value;
    }

    private static Sheet Export(params object?[] row) => ExportRows(row);

    // Reads the workbook back, and checks every one against the Open XML schema on the way.
    private static Sheet ExportRows(params object?[][] rows)
    {
        var data = new QueryResponse();
        for (var i = 0; i < rows[0].Length; i++) data.Columns.Add("c" + i);
        foreach (var row in rows) data.Rows.Add(row.ToList()!);
        using var stream = new MemoryStream(new ConvertManager().ToExcel(data));
        using var doc = SpreadsheetDocument.Open(stream, false);
        Assert.Empty(new OpenXmlValidator().Validate(doc).Select(e => $"{e.Path?.XPath}: {e.Description}"));

        var sheet = doc.WorkbookPart!.WorksheetParts.First().Worksheet!;
        return new Sheet(
            sheet.Descendants<Cell>().ToDictionary(c => c.CellReference!.Value!, c => (Cell)c.CloneNode(true)),
            sheet.Descendants<Column>().ToDictionary(c => c.Min!.Value, c => c.Width!.Value),
            doc.WorkbookPart.WorkbookStylesPart!.Stylesheet!.CellFormats!.Elements<CellFormat>()
                .Select(f => (CellFormat)f.CloneNode(true)).ToList());
    }

    [Fact]
    public void EveryNumericType_IsANumberCell()
    {
        var sheet = Export((short)3, 7, 8L, 1.5f, 2.25d, 189.00m, (byte)1, -4.5m);
        sheet.AssertNumber("A2", "3");
        sheet.AssertNumber("B2", "7");
        sheet.AssertNumber("C2", "8");
        sheet.AssertNumber("D2", "1.5");
        sheet.AssertNumber("E2", "2.25");
        sheet.AssertNumber("F2", "189");
        sheet.AssertNumber("G2", "1");
        sheet.AssertNumber("H2", "-4.5");
    }

    [Fact]
    public void Floats_KeepTheirOwnDigits()
    {
        var sheet = Export(1.1f, -0.1f, 16777216f);
        sheet.AssertNumber("A2", "1.1");
        sheet.AssertNumber("B2", "-0.1");
        sheet.AssertNumber("C2", "16777216");
    }

    [Fact]
    public void IntegerPartBeyondFifteenDigits_StaysExactAsText()
    {
        var sheet = Export(123456789012345L, -123456789012345L, 1234567890123456L, -1234567890123456789L,
            ulong.MaxValue, 1234567890123456.5m);
        sheet.AssertNumber("A2", "123456789012345");
        sheet.AssertNumber("B2", "-123456789012345");
        sheet.AssertText("C2", "1234567890123456");
        sheet.AssertText("D2", "-1234567890123456789");
        sheet.AssertText("E2", "18446744073709551615");
        sheet.AssertText("F2", "1234567890123456.5");
    }

    [Fact]
    public void LongDecimals_StayNumbers()
    {
        // PostgreSQL's AVG returns about 16 decimals: the column must not split into text and numbers.
        var sheet = ExportRows([63.0000000000000000m], [33.3333333333333333m], [0.12345678901234567890m], [123456789012345.678m]);
        sheet.AssertNumber("A2", "63");
        foreach (var (address, expected) in new[] { ("A3", 33.3333333333333333d), ("A4", 0.12345678901234567890d), ("A5", 123456789012345.678d) })
        {
            sheet.AssertNumber(address, expected.ToString("R", CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public void NonFiniteNumbers_AreText()
    {
        var sheet = Export(double.NaN, double.PositiveInfinity, double.NegativeInfinity, float.NaN, float.PositiveInfinity);
        sheet.AssertText("A2", "NaN");
        sheet.AssertText("B2", "Infinity");
        sheet.AssertText("C2", "-Infinity");
        sheet.AssertText("D2", "NaN");
        sheet.AssertText("E2", "Infinity");
    }

    [Fact]
    public void Nulls_LeaveTheCellOut()
    {
        var sheet = ExportRows([null, 1, null], [new DateOnly(2025, 3, 9), null, "x"]);
        Assert.Equal(["A1", "A3", "B1", "B2", "C1", "C3"], sheet.Cells.Keys.Order());
        sheet.AssertNumber("B2", "1");
        sheet.AssertNumber("A3", "45725", DateFormat);
        sheet.AssertText("C3", "x");
    }

    [Fact]
    public void DatesAndTimes_AreNumberCellsWithDateStyles()
    {
        var sheet = Export(new DateTime(2025, 3, 9, 12, 0, 0), new DateOnly(2025, 3, 9), new TimeOnly(18, 0), "text", true);
        sheet.AssertNumber("A2", "45725.5", DateTimeFormat);
        sheet.AssertNumber("B2", "45725", DateFormat);
        sheet.AssertNumber("C2", "0.75", TimeFormat);
        sheet.AssertText("D2", "text");
        Assert.Equal(CellValues.Boolean, sheet["E2"].DataType!.Value);
        Assert.Equal("1", sheet["E2"].CellValue!.Text);
    }

    [Fact]
    public void TimeSpans_AreTimesUnderADay_OtherwiseText()
    {
        var sheet = Export(TimeSpan.Zero, new TimeSpan(6, 0, 0), new TimeSpan(1, 0, 0, 0), new TimeSpan(1, 2, 30, 0), new TimeSpan(-1, 0, 0));
        sheet.AssertNumber("A2", "0", TimeFormat);
        sheet.AssertNumber("B2", "0.25", TimeFormat);
        sheet.AssertText("C2", "1.00:00:00");
        sheet.AssertText("D2", "1.02:30:00");
        sheet.AssertText("E2", "-01:00:00");
    }

    [Fact]
    public void DateTimeOffsets_AreWrittenInUtc()
    {
        var noon = new DateTime(2025, 1, 1, 12, 0, 0);
        var sheet = Export(new DateTimeOffset(noon, TimeSpan.Zero), new DateTimeOffset(noon, TimeSpan.FromHours(6)),
            new DateTimeOffset(noon.AddHours(6), TimeSpan.FromHours(6)));
        sheet.AssertNumber("A2", "45658.5", DateTimeFormat);
        sheet.AssertNumber("B2", "45658.25", DateTimeFormat);
        sheet.AssertNumber("C2", "45658.5", DateTimeFormat);
    }

    // Years 1-99 (ToOADate throws), before Excel's calendar starts, and its false 29 February 1900.
    [Theory]
    [InlineData(1, 1, 1, "0001-01-01")]
    [InlineData(99, 12, 31, "0099-12-31")]
    [InlineData(100, 1, 1, "0100-01-01")]
    [InlineData(1899, 12, 29, "1899-12-29")]
    [InlineData(1899, 12, 30, "1899-12-30")]
    [InlineData(1900, 1, 1, "1900-01-01")]
    [InlineData(1900, 2, 28, "1900-02-28")]
    public void DatesExcelCannotShow_AreIsoText(int year, int month, int day, string iso)
    {
        var date = new DateTime(year, month, day);
        var sheet = Export(date, new DateOnly(year, month, day), new DateTimeOffset(date, TimeSpan.Zero), date.AddHours(6.5).AddMilliseconds(250));
        sheet.AssertText("A2", iso + "T00:00:00");
        sheet.AssertText("B2", iso);
        sheet.AssertText("C2", iso + "T00:00:00Z");
        sheet.AssertText("D2", iso + "T06:30:00.25");
    }

    [Fact]
    public void FirstDateExcelShowsCorrectly_IsADateCell()
    {
        var date = new DateTime(1900, 3, 1);
        var sheet = Export(date, new DateOnly(1900, 3, 1), new DateTimeOffset(date, TimeSpan.Zero),
            new DateTimeOffset(date, TimeSpan.FromHours(1)), DateOnly.MaxValue);
        sheet.AssertNumber("A2", "61", DateTimeFormat);
        sheet.AssertNumber("B2", "61", DateFormat);
        sheet.AssertNumber("C2", "61", DateTimeFormat);
        sheet.AssertText("D2", "1900-02-28T23:00:00Z"); // the UTC date decides
        sheet.AssertNumber("E2", "2958465", DateFormat);
    }

    [Fact]
    public void DateColumns_AreWideEnoughForTheirDates()
    {
        // The dates come after a null and under other columns: the whole column decides the width.
        var sheet = ExportRows(
            ["a", null, null, null, 1],
            ["b", new DateOnly(2025, 12, 25), new DateTime(2025, 12, 25, 12, 30, 0), DateTimeOffset.UnixEpoch, 2]);
        Assert.Equal(9, sheet.Widths[1]);
        Assert.InRange(sheet.Widths[2], 11, 12);
        Assert.InRange(sheet.Widths[3], 17, 20);
        Assert.InRange(sheet.Widths[4], 17, 20);
        Assert.Equal(9, sheet.Widths[5]);
    }

    [Fact]
    public void LargeExport_DoesNotSaveTheSheetForEveryCell()
    {
        // About a second; saving per cell took about 40. The limit leaves room for a slow build machine.
        var data = new QueryResponse();
        for (var i = 0; i < 6; i++) data.Columns.Add("c" + i);
        for (var i = 0; i < 2000; i++)
        {
            data.Rows.Add([i + 0.5m, new DateOnly(2025, 1, 1), new DateTime(2025, 1, 1), new TimeOnly(6, 0), true, 1.5d]);
        }

        var watch = Stopwatch.StartNew();
        new ConvertManager().ToExcel(data);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"Took {watch.Elapsed}");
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
            var sheet = Export(1234.5d, 189.25m, 1.1f, new DateTime(2025, 3, 9, 12, 0, 0), new DateOnly(2025, 3, 9),
                new DateTime(1850, 3, 9, 12, 0, 0), 1234567890123456.5m, -33.3333333333333333m);
            sheet.AssertNumber("A2", "1234.5");
            sheet.AssertNumber("B2", "189.25");
            sheet.AssertNumber("C2", "1.1");
            sheet.AssertNumber("D2", "45725.5", DateTimeFormat);
            sheet.AssertNumber("E2", "45725", DateFormat);
            sheet.AssertText("F2", "1850-03-09T12:00:00");
            sheet.AssertText("G2", "1234567890123456.5");
            sheet.AssertNumber("H2", (-33.3333333333333333d).ToString("R", CultureInfo.InvariantCulture));
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = saved;
        }
    }
}
