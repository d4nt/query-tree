using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using QueryTree.Models;

namespace QueryTree.Managers
{
    public class ConvertManager
    {
        
        private void PopulateData(QueryResponse data, SpreadsheetDocument spreadsheet)
        {
            Excel.AddWorksheet(spreadsheet, "Data");
            var worksheet = spreadsheet.WorkbookPart.WorksheetParts.First().Worksheet;

            // add header
            uint col = 1, row = 1;
            foreach (string column in data.Columns)
            {
                Excel.SetCellValue(spreadsheet, worksheet, col, row, column, false, false);
                
                //if (columnType == "datetime")
                //{
                //    using (ExcelRange range = ws.Cells[2, col, 1 + data.Rows.Count, col])
                //    {
                //        range.Style.Numberformat.Format = "dd/mm/yyyy hh:mm";
                //    }
               // }
                
                col++;
            }

            //using (ExcelRange range = ws.Cells[row, 1, row, col - 1])
            //{
            //    range.Style.Font.Bold = true;
            //}

            row++;

            var widths = new SortedDictionary<uint, int>();

            foreach (var rowData in data.Rows)
            {
                col = 1;
                foreach (var cellData in rowData)
                {
                    if (cellData != null)
                    {
                        WriteCell(spreadsheet, worksheet, col, row, cellData);

                        var width = MinimumWidth(cellData);
                        if (width > widths.GetValueOrDefault(col)) widths[col] = width;
                    }

                    col++;
                }

                row++;
            }

            foreach (var (column, width) in widths)
            {
                Excel.SetColumnWidth(worksheet, (int)column, width, false);
            }

            // The only save: saving after each cell would write the whole sheet out every time.
            worksheet.Save();
        }

        // Excel keeps 15 significant digits: a longer whole number (an id, say) would silently change.
        private const int MaxIntegerDigits = 15;

        // Excel's first reliable date. Its calendar has a 29 February 1900 that never was, so the serials
        // before this are a day out, and it can't show dates before 1900 at all.
        private static readonly DateTime FirstExcelDate = new(1900, 3, 1);

        // Style indexes from Excel.AddBasicStyles
        private const uint DateTimeStyle = 1, DateStyle = 4, TimeStyle = 5;

        // Column widths in characters. Excel shows ##### for a date that doesn't fit its column.
        private const int DateTimeWidth = 20, DateWidth = 12;

        private static int MinimumWidth(object value) => value switch
        {
            DateTime or DateTimeOffset => DateTimeWidth,
            DateOnly => DateWidth,
            _ => 0
        };

        private static void WriteCell(SpreadsheetDocument spreadsheet, Worksheet worksheet, uint col, uint row, object value)
        {
            switch (value)
            {
                case DateTime dt:
                    WriteDate(dt, DateTimeStyle, "yyyy-MM-ddTHH:mm:ss.FFFFFFF");
                    break;
                case DateTimeOffset dto:
                    // A cell has no offset, so every row is written in UTC: the same moment is the same
                    // value and the column sorts by time.
                    WriteDate(dto.UtcDateTime, DateTimeStyle, "yyyy-MM-ddTHH:mm:ss.FFFFFFFZ");
                    break;
                case DateOnly d:
                    WriteDate(d.ToDateTime(TimeOnly.MinValue), DateStyle, "yyyy-MM-dd");
                    break;
                case TimeOnly t:
                    WriteNumber(t.ToTimeSpan().TotalDays, TimeStyle);
                    break;
                case TimeSpan ts when ts >= TimeSpan.Zero && ts < TimeSpan.FromDays(1):
                    WriteNumber(ts.TotalDays, TimeStyle);
                    break;
                case bool b:
                    Excel.SetCellValue(spreadsheet, worksheet, col, row, b, null, false);
                    break;
                case double d when double.IsFinite(d):
                    WriteNumber(d, null);
                    break;
                case float f when float.IsFinite(f):
                    // Through its shortest text: widening 1.1f directly gives 1.100000023841858.
                    WriteNumber(double.Parse(Text(f), CultureInfo.InvariantCulture), null);
                    break;
                case sbyte or byte or short or ushort or int or uint or long or ulong or decimal
                    when IntegerDigits(Text(value)) <= MaxIntegerDigits:
                    // Decimals past 15 digits (an average, say) are rounded, so the column stays numeric.
                    WriteNumber(double.Parse(Text(value), CultureInfo.InvariantCulture), null);
                    break;
                default:
                    WriteText(Text(value));
                    break;
            }

            void WriteNumber(double number, uint? style) =>
                Excel.SetCellValue(spreadsheet, worksheet, col, row, number, style, false);

            void WriteText(string text) =>
                Excel.SetCellValue(spreadsheet, worksheet, col, row, text, false, false);

            void WriteDate(DateTime date, uint style, string isoFormat)
            {
                if (date >= FirstExcelDate)
                {
                    Excel.SetCellValue(spreadsheet, worksheet, col, row, date, style, false);
                }
                else
                {
                    WriteText(date.ToString(isoFormat, CultureInfo.InvariantCulture));
                }
            }
        }

        private static string Text(object value) => Convert.ToString(value, CultureInfo.InvariantCulture);

        private static int IntegerDigits(string number) => number.TrimStart('-').Split('.')[0].Length;

        public byte[] ToExcel(QueryResponse data)
        {
            var stream = new MemoryStream();
            
            DocumentFormat.OpenXml.Packaging.SpreadsheetDocument spreadsheet;
            
            spreadsheet = Excel.CreateWorkbook(stream);
            
            Excel.AddBasicStyles(spreadsheet);
            
            PopulateData(data, spreadsheet);

            spreadsheet.Save();
            spreadsheet.Dispose();
            
            stream.Flush();

            return stream.ToArray();
        }
    }
}