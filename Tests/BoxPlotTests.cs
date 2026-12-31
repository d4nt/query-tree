using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using static QueryTree.Engine.Tests.EngineTestSupport;

namespace QueryTree.Engine.Tests
{
    /// <summary>
    /// The "Box Plot" node: minimum, quartiles and maximum per axis value, worked out by the database
    /// over the whole input. PostgreSQL and Snowflake use the PERCENTILE_CONT aggregate, SQL Server its
    /// window form, MySQL ROW_NUMBER() and COUNT() OVER. That they give the same numbers is checked on
    /// live databases (RealDatabaseMatrixApiTests).
    /// </summary>
    public class BoxPlotTests
    {
        private const DatabaseType SS = DatabaseType.SQLServer;
        private const DatabaseType PG = DatabaseType.PostgreSQL;
        private const DatabaseType MY = DatabaseType.MySQL;
        private const DatabaseType SF = DatabaseType.Snowflake;

        public static IEnumerable<object[]> EveryDialect() => new[] { SS, PG, MY, SF }.Select(d => new object[] { d });

        private static Dictionary<string, object> BoxPlot(string axis = "Name", object series = null, string input = "e") =>
            Node("b", "Box Plot", "Inputs", new[] { input }, "HorizontalAxis", axis, "DataSeriesColumnIndexes", series ?? new[] { 2 });

        [Theory]
        [InlineData(PG, "DOUBLE PRECISION")]
        [InlineData(SF, "FLOAT")]
        public void PercentileContAggregate(DatabaseType d, string type)
        {
            var value = $"CAST(Column_2 AS {type})";
            Assert.Contains(Cte("b", $"SELECT Column_1 AS Column_0,MIN({value}) AS Column_1," +
                $"PERCENTILE_CONT(0.25) WITHIN GROUP (ORDER BY {value}) AS Column_2," +
                $"PERCENTILE_CONT(0.50) WITHIN GROUP (ORDER BY {value}) AS Column_3," +
                $"PERCENTILE_CONT(0.75) WITHIN GROUP (ORDER BY {value}) AS Column_4," +
                $"MAX({value}) AS Column_5 FROM node_e GROUP BY Column_1"), Sql(d, "b", Employees, BoxPlot()));
        }

        [Fact]
        public void SqlServer_PercentileContOver_ReducedToOneRowPerGroup()
        {
            const string value = "CAST(Column_2 AS FLOAT)";
            const string over = "WITHIN GROUP (ORDER BY " + value + ") OVER (PARTITION BY Column_1)";
            Assert.Contains(Cte("b", "SELECT Column_1 AS Column_0,MIN(box_value) AS Column_1," +
                "MIN(box_quartile_1) AS Column_2,MIN(box_quartile_2) AS Column_3,MIN(box_quartile_3) AS Column_4,MAX(box_value) AS Column_5 " +
                $"FROM (SELECT Column_1,{value} AS box_value,PERCENTILE_CONT(0.25) {over} AS box_quartile_1," +
                $"PERCENTILE_CONT(0.50) {over} AS box_quartile_2,PERCENTILE_CONT(0.75) {over} AS box_quartile_3 " +
                "FROM node_e) AS table_b GROUP BY Column_1"), Sql(SS, "b", Employees, BoxPlot()));
        }

        [Fact]
        public void MySql_InterpolatesBetweenNumberedRows()
        {
            static string Quartile(string p) =>
                $"SUM(CASE box_row WHEN {p} DIV 4 THEN box_value * (0.25 * (4 - {p} % 4)) WHEN {p} DIV 4 + 1 THEN box_value * (0.25 * ({p} % 4)) END)";

            var sql = Sql(MY, "b", Employees, BoxPlot());

            Assert.Contains("(SELECT Column_1 AS Column_0,MIN(box_value) AS Column_1," +
                $"{Quartile("(box_count * 1 + 3)")} AS Column_2,{Quartile("(box_count * 2 + 2)")} AS Column_3,{Quartile("(box_count * 3 + 1)")} AS Column_4," +
                "MAX(box_value) AS Column_5 FROM (SELECT Column_1,Column_2 AS box_value," +
                "ROW_NUMBER() OVER (PARTITION BY Column_1 ORDER BY CASE WHEN Column_2 IS NULL THEN 1 ELSE 0 END,Column_2) AS box_row," +
                "COUNT(Column_2) OVER (PARTITION BY Column_1) AS box_count FROM (SELECT table_e.", sql);
            Assert.Contains(") AS node_e) AS table_b GROUP BY Column_1) AS results ORDER BY results.Column_0 ASC", sql);
        }

        /// <summary>The arithmetic of the MySQL quartiles, against linear interpolation at q(n - 1)/4.</summary>
        [Fact]
        public void MySqlRowsAndWeights_AreThoseOfPercentileCont()
        {
            for (var n = 1; n <= 50; n++)
            {
                var values = Enumerable.Range(1, n).Select(i => (decimal)(i * i)).ToArray(); // row i holds values[i - 1]
                for (var q = 1; q <= 3; q++)
                {
                    var p = n * q + 4 - q;
                    decimal Row(int row) => row >= 1 && row <= n ? values[row - 1] : 0m;
                    var actual = Row(p / 4) * (0.25m * (4 - p % 4)) + Row(p / 4 + 1) * (0.25m * (p % 4));

                    var at = q * (n - 1) / 4m;
                    var below = (int)Math.Floor(at);
                    var above = Math.Min(below + 1, n - 1);
                    Assert.Equal(values[below] + (values[above] - values[below]) * (at - below), actual);
                }
            }
        }

        [Theory]
        [MemberData(nameof(EveryDialect))]
        public void Metadata(DatabaseType d)
        {
            var node = Node(BuildQuery(d, Employees, BoxPlot("Hired")), "b");

            Assert.True(node.IsConfigured());
            Assert.Equal(new[] { "Hired", "Minimum DeptID", "Lower quartile DeptID", "Median DeptID", "Upper quartile DeptID", "Maximum DeptID" }, node.GetColumns());
            Assert.Equal(new[] { "datetime", "double", "double", "double", "double", "double" }, node.GetColumnTypes());
        }

        [Theory]
        [MemberData(nameof(EveryDialect))]
        public void FilterValuesAreBoundOnce_InFetchPageAndCount(DatabaseType d)
        {
            var query = BuildQuery(d, Employees, Filter("f", "e", 1, "EqualTo", "O'Brien"), BoxPlot(input: "f"));

            foreach (var command in new[] { query.GetCommand("b"), query.GetCommand("b", 0, 10), query.GetRowCountCommand("b") })
            {
                var parameter = Assert.Single(command.Parameters);
                Assert.Equal("O'Brien", parameter.Value);
                Assert.Single(Regex.Matches(command.Sql, Regex.Escape(parameter.Key) + @"\b"));
                Assert.DoesNotContain("O'Brien", command.Sql);
            }
        }

        [Theory]
        [InlineData(SS, "]", "[a]]]", "[Median v]]]")]
        [InlineData(PG, "\"", "\"a\"\"\"", "\"Median v\"\"\"")]
        [InlineData(MY, "`", "`a```", "`Median v```")]
        [InlineData(SF, "\"", "\"a\"\"\"", "\"Median v\"\"\"")]
        public void ColumnNamesAreQuoted(DatabaseType d, string quote, string axis, string median)
        {
            var tables = new List<ITableInfo>
            {
                new MockTableInfo
                {
                    DisplayName = "t",
                    Columns = new List<IColumnInfo> { new MockColumnInfo { Name = "a" + quote, DataType = "varchar" }, new MockColumnInfo { Name = "v" + quote, DataType = "decimal" } }
                }
            };
            var sql = new Query(d, Json(Table("e", "t"), BoxPlot("a" + quote, new[] { 1 })), tables).GetSql("b");

            Assert.Contains("Column_0 AS " + axis + ",", sql);
            Assert.Contains("Column_3 AS " + median + ",", sql);
        }

        [Theory]
        [InlineData(SS, "Column_0 ASC,Column_1 ASC,Column_2 ASC,Column_3 ASC,Column_4 ASC,Column_5 ASC)")]
        [InlineData(PG, "Column_0 ASC,Column_1 ASC,Column_2 ASC,Column_3 ASC,Column_4 ASC,Column_5 ASC)")]
        [InlineData(MY, " LIMIT 0, 10")]
        [InlineData(SF, " LIMIT 10 OFFSET 0")]
        public void APageIsInOrderOfTheAxis(DatabaseType d, string expected)
        {
            var sql = BuildQuery(d, Employees, BoxPlot()).GetSql("b", 0, 10);

            Assert.Contains(expected, sql);
            Assert.Matches(@"ORDER BY \w*\.?Column_0 ASC", sql);
        }

        /// <summary>Grouping has computed an extracted column, so later nodes can break ties by it.</summary>
        [Fact]
        public void AnExtractedColumnCanBeTheAxis()
        {
            var extract = Node("x", "Extract", "Inputs", new[] { "e" }, "InputColumnIndex", 1, "StartType", "1", "EndType", "1", "ResultColumnName", "Part");
            var sort = Node("s", "Sort", "Inputs", new[] { "b" }, "SortColumns", new[] { "Median DeptID" }, "SortDirections", new[] { false });
            var sql = BuildQuery(PG, Employees, extract, BoxPlot("Part", input: "x"), sort).GetSql("s", 0, 10);

            Assert.Contains("ORDER BY Column_3 DESC,Column_0 ASC,Column_1 ASC,", sql);
        }

        [Theory]
        [InlineData(SS, 1, "varchar")]
        [InlineData(PG, 3, "datetime")]
        [InlineData(MY, 4, "bit")]
        [InlineData(SF, 1, "varchar")]
        public void ANonNumberColumnIsRefused(DatabaseType d, int column, string type)
        {
            var query = BuildQuery(d, Employees, BoxPlot(series: new[] { column }));

            foreach (var build in new Func<object>[] { () => query.GetSql("b"), () => query.GetCommand("b", 0, 10), () => query.GetRowCountCommand("b") })
            {
                var e = Assert.Throws<QueryDefinitionException>(build);
                Assert.StartsWith("A box plot needs a column of numbers", e.Message);
                Assert.Contains(type, e.Message);
                Assert.EndsWith("Choose a number column.", e.Message);
            }
        }

        [Theory]
        [InlineData("Gone", 2)] // renamed or removed upstream since the report was saved
        [InlineData(null, 2)]
        [InlineData("Name", 99)]
        [InlineData("Name", -1)]
        [InlineData("Name", null)]
        public void AMissingColumnIsRefused(string axis, int? value)
        {
            var query = BuildQuery(PG, Employees, BoxPlot(axis, value == null ? new int[0] : new[] { value.Value }));

            Assert.False(Node(query, "b").IsConfigured());
            Assert.Equal(Node(query, "b").GetColumns().Count, Node(query, "b").GetColumnTypes().Count);
            Assert.StartsWith("The box plot needs", Assert.Throws<QueryDefinitionException>(() => query.GetSql("b")).Message);
        }

        [Fact]
        public void PostgreSqlMoney_IsCastThroughNumeric()
        {
            var tables = new List<ITableInfo>
            {
                new MockTableInfo
                {
                    DisplayName = "payments",
                    Columns = new List<IColumnInfo> { new MockColumnInfo { Name = "Kind", DataType = "text" }, new MockColumnInfo { Name = "Amount", DataType = "money" } }
                }
            };
            var sql = new Query(PG, Json(Table("e", "payments"), BoxPlot("Kind", new[] { 1 })), tables).GetSql("b");

            Assert.Contains("MIN(CAST(CAST(Column_1 AS NUMERIC) AS DOUBLE PRECISION))", sql);
        }
    }
}
