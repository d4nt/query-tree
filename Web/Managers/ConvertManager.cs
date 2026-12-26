using System;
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

            foreach (var rowData in data.Rows)
            {
                col = 1;
                foreach (var cellData in rowData)
                {
                    if (cellData != null)
                    {
                        WriteCell(spreadsheet, worksheet, col, row, cellData);
                    }

                    col++;
                }

                row++;
            }

            worksheet.Save();
        }

        // Excel keeps 15 significant digits; a number with more would silently lose its tail.
        private const int MaxExactDigits = 15;

        // Style indexes from Excel.AddBasicStyles
        private const uint DateTimeStyle = 1, DateStyle = 4, TimeStyle = 5;

        private static void WriteCell(SpreadsheetDocument spreadsheet, Worksheet worksheet, uint col, uint row, object value)
        {
            switch (value)
            {
                case DateTime dt:
                    Excel.SetCellValue(spreadsheet, worksheet, col, row, dt, DateTimeStyle, true);
                    break;
                case DateTimeOffset dto:
                    Excel.SetCellValue(spreadsheet, worksheet, col, row, dto.DateTime, DateTimeStyle, true);
                    break;
                case DateOnly d:
                    Excel.SetCellValue(spreadsheet, worksheet, col, row, d.ToDateTime(TimeOnly.MinValue), DateStyle, true);
                    break;
                case TimeOnly t:
                    Excel.SetCellValue(spreadsheet, worksheet, col, row, t.ToTimeSpan().TotalDays, TimeStyle, true);
                    break;
                case TimeSpan ts when ts >= TimeSpan.Zero && ts < TimeSpan.FromDays(1):
                    Excel.SetCellValue(spreadsheet, worksheet, col, row, ts.TotalDays, TimeStyle, true);
                    break;
                case bool b:
                    Excel.SetCellValue(spreadsheet, worksheet, col, row, b, null, true);
                    break;
                case sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal:
                    var text = Convert.ToString(value, CultureInfo.InvariantCulture);
                    if (value is float or double && !double.IsFinite(Convert.ToDouble(value)))
                    {
                        Excel.SetCellValue(spreadsheet, worksheet, col, row, text, false, false);
                    }
                    else if (value is double or float || SignificantDigits(text) <= MaxExactDigits)
                    {
                        Excel.SetCellValue(spreadsheet, worksheet, col, row, Convert.ToDouble(value, CultureInfo.InvariantCulture), null, true);
                    }
                    else
                    {
                        // A big integer or high-precision decimal stays exact, as text.
                        Excel.SetCellValue(spreadsheet, worksheet, col, row, text, false, false);
                    }
                    break;
                default:
                    Excel.SetCellValue(spreadsheet, worksheet, col, row, Convert.ToString(value, CultureInfo.InvariantCulture), false, false);
                    break;
            }
        }

        private static int SignificantDigits(string text)
        {
            var digits = text.Where(char.IsDigit).ToArray();
            var start = 0;
            while (start < digits.Length - 1 && digits[start] == '0') start++;
            var end = digits.Length;
            if (text.Contains('.'))
            {
                while (end > start + 1 && digits[end - 1] == '0') end--;
            }
            return end - start;
        }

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