using System;
using System.Linq;
using Xunit;
using QueryTree.Engine;
using System.Collections.Generic;
using static QueryTree.Engine.Tests.EngineTestSupport;

namespace QueryTree.Engine.Tests
{
    /// <summary>
    /// Extract node SQL per dialect and start/end type. employees has six columns, so the
    /// extracted value is Column_6.
    /// </summary>
    public class ExtractTests
    {
        private const DatabaseType SS = DatabaseType.SQLServer;
        private const DatabaseType PG = DatabaseType.PostgreSQL;
        private const DatabaseType MY = DatabaseType.MySQL;

        private static Dictionary<string, object> Extract(int column, int startType, int endType,
            int startPosition = 0, string startSearch = null, int endPosition = 0, string endSearch = null, string result = "Part") =>
            Node("x", "Extract", "Inputs", new[] { "e" }, "InputColumnIndex", column,
                "StartType", startType.ToString(), "StartPosition", startPosition, "StartSearch", startSearch,
                "EndType", endType.ToString(), "EndPosition", endPosition, "EndSearch", endSearch, "ResultColumnName", result);

        private static string ExtractedColumn(DatabaseType d, Dictionary<string, object> extract)
        {
            var sql = Sql(d, "x", Employees, extract);
            const string marker = "SELECT *, ";
            var start = sql.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(start >= 0, sql);
            start += marker.Length;
            var end = sql.IndexOf(" AS Column_6 FROM " + (d == MY ? "(SELECT table_e." : "node_e )"), start, StringComparison.Ordinal);
            Assert.True(end >= 0, sql);
            return sql.Substring(start, end - start);
        }

        [Theory]
        [InlineData(SS)]
        [InlineData(PG)]
        [InlineData(MY)]
        public void WholeValue(DatabaseType d)
        {
            Assert.Equal("Column_1", ExtractedColumn(d, Extract(1, 1, 1)));
        }

        [Theory]
        [InlineData(SS, "SUBSTRING(Column_1, 2, LEN(Column_1) - (2 - 1))")]
        [InlineData(PG, "SUBSTRING(Column_1, 2, LENGTH(Column_1) - (2 - 1))")]
        [InlineData(MY, "SUBSTRING(Column_1, 2, LENGTH(Column_1) - (2 - 1))")]
        public void FromPositionToTheEnd(DatabaseType d, string expected)
        {
            Assert.Equal(expected, ExtractedColumn(d, Extract(1, 2, 1, startPosition: 2)));
        }

        [Theory]
        [InlineData(SS)]
        [InlineData(PG)]
        [InlineData(MY)]
        public void FromTheBeginningForALength(DatabaseType d)
        {
            Assert.Equal("SUBSTRING(Column_1, 1, 4)", ExtractedColumn(d, Extract(1, 1, 3, endPosition: 4)));
        }

        [Theory]
        [InlineData(SS)]
        [InlineData(PG)]
        [InlineData(MY)]
        public void BetweenPositions(DatabaseType d)
        {
            Assert.Equal("SUBSTRING(Column_1, 2, 5 - 2)", ExtractedColumn(d, Extract(1, 2, 2, startPosition: 2, endPosition: 5)));
        }

        [Theory]
        [InlineData(SS, "SUBSTRING(Column_1, CHARINDEX(N'@', Column_1), CHARINDEX(N'.', Column_1, CHARINDEX(N'@', Column_1)) - (CHARINDEX(N'@', Column_1)))")]
        [InlineData(MY, "SUBSTRING(Column_1, LOCATE('@', Column_1), LOCATE('.', Column_1, LOCATE('@', Column_1)) - (LOCATE('@', Column_1)))")]
        // POSITION in the substring from the start is relative to the start: length = position - 1.
        [InlineData(PG, "SUBSTRING(Column_1, POSITION('@' IN Column_1), POSITION('.' IN SUBSTRING(Column_1 FROM POSITION('@' IN Column_1))) - 1)")]
        public void OnFirstOccurrenceToNextOccurrence(DatabaseType d, string expected)
        {
            Assert.Equal(expected, ExtractedColumn(d, Extract(1, 3, 4, startSearch: "@", endSearch: ".")));
        }

        [Theory]
        [InlineData(SS, "SUBSTRING(Column_1, CHARINDEX(N'ab', Column_1) + 2, CHARINDEX(N'xyz', Column_1, CHARINDEX(N'ab', Column_1) + 2) + 3 - (CHARINDEX(N'ab', Column_1) + 2))")]
        [InlineData(MY, "SUBSTRING(Column_1, LOCATE('ab', Column_1) + 2, LOCATE('xyz', Column_1, LOCATE('ab', Column_1) + 2) + 3 - (LOCATE('ab', Column_1) + 2))")]
        [InlineData(PG, "SUBSTRING(Column_1, POSITION('ab' IN Column_1) + 2, POSITION('xyz' IN SUBSTRING(Column_1 FROM POSITION('ab' IN Column_1) + 2)) + 3 - 1)")]
        public void AfterFirstOccurrenceToAfterNextOccurrence(DatabaseType d, string expected)
        {
            Assert.Equal(expected, ExtractedColumn(d, Extract(1, 4, 5, startSearch: "ab", endSearch: "xyz")));
        }

        [Theory]
        [InlineData(SS, "SUBSTRING(Column_1, CHARINDEX(N'ab', Column_1) + 2, LEN(Column_1) - (CHARINDEX(N'ab', Column_1) + 2 - 1))")]
        [InlineData(PG, "SUBSTRING(Column_1, POSITION('ab' IN Column_1) + 2, LENGTH(Column_1) - (POSITION('ab' IN Column_1) + 2 - 1))")]
        [InlineData(MY, "SUBSTRING(Column_1, LOCATE('ab', Column_1) + 2, LENGTH(Column_1) - (LOCATE('ab', Column_1) + 2 - 1))")]
        public void AfterFirstOccurrenceToTheEnd(DatabaseType d, string expected)
        {
            Assert.Equal(expected, ExtractedColumn(d, Extract(1, 4, 1, startSearch: "ab")));
        }

        [Theory]
        [InlineData(SS, 0, "SUBSTRING(CAST(Column_0 AS VARCHAR(MAX)), 1, 4)")]
        [InlineData(SS, 3, "SUBSTRING(CONVERT(VARCHAR(30), Column_3, 20), 1, 4)")]
        [InlineData(SS, 5, "SUBSTRING(Column_5, 1, 4)")]
        // Regression: PostgreSQL has no implicit text cast for SUBSTRING on numbers or dates.
        [InlineData(PG, 0, "SUBSTRING(cast(Column_0 as text), 1, 4)")]
        [InlineData(PG, 3, "SUBSTRING(cast(Column_3 as text), 1, 4)")]
        [InlineData(PG, 5, "SUBSTRING(Column_5, 1, 4)")]
        [InlineData(MY, 0, "SUBSTRING(Column_0, 1, 4)")]
        [InlineData(MY, 3, "SUBSTRING(Column_3, 1, 4)")]
        [InlineData(MY, 5, "SUBSTRING(Column_5, 1, 4)")]
        public void NonTextColumnsAreConvertedToText(DatabaseType d, int column, string expected)
        {
            Assert.Equal(expected, ExtractedColumn(d, Extract(column, 1, 3, endPosition: 4)));
        }

        [Theory]
        [InlineData(SS)]
        [InlineData(PG)]
        [InlineData(MY)]
        public void SearchTextIsBound(DatabaseType d)
        {
            var command = BuildQuery(d, Employees, Extract(1, 3, 4, startSearch: "x' --", endSearch: "@")).GetCommand("x");

            Assert.Equal(new[] { "x' --", "@" }, command.Parameters.Select(p => p.Value));
            Assert.DoesNotContain("x'", command.Sql);
            Assert.Contains("@qtp0", command.Sql);
            Assert.Contains("@qtp1", command.Sql);
        }

        [Theory]
        [InlineData(SS)]
        [InlineData(PG)]
        [InlineData(MY)]
        public void OutputColumns(DatabaseType d)
        {
            var sql = Sql(d, "x", Employees, Extract(1, 1, 3, endPosition: 2, result: "Initials"));

            var quote = d == SS ? "[Initials]" : d == PG ? "\"Initials\"" : "`Initials`";
            Assert.Contains("Column_6 AS " + quote + " FROM ", sql);
        }

        [Fact]
        public void Metadata()
        {
            var query = BuildQuery(MY, Employees, Extract(1, 1, 1, result: "Copy"),
                Node("dates", "Extract", "Inputs", new[] { "e" }, "InputColumnIndex", 3, "ResultColumnName", "Year"),
                Node("unnamed", "Extract", "Inputs", new[] { "e" }, "InputColumnIndex", 1, "ResultColumnName", " "),
                Node("orphan", "Extract", "Inputs", new string[0], "ResultColumnName", "Copy"));

            var extract = Node(query, "x");
            Assert.True(extract.IsConfigured());
            Assert.Equal(new[] { "ID", "Name", "DeptID", "Hired", "Active", "Notes", "Copy" }, extract.GetColumns());
            Assert.Equal(new[] { "int", "varchar", "int", "datetime", "bit", "xml", "varchar" }, extract.GetColumnTypes());
            Assert.Equal("VARCHAR", Node(query, "dates").GetColumnTypes()[6]);
            Assert.False(Node(query, "unnamed").IsConfigured());
            Assert.False(Node(query, "orphan").IsConfigured());
            Assert.Empty(Node(query, "orphan").GetColumnTypes());
        }
    }
}
