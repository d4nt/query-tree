using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using static QueryTree.Engine.Tests.EngineTestSupport;

namespace QueryTree.Engine.Tests
{
    /// <summary>
    /// The Summarize node's Median (AggregationFunction 6): a true median, the same on every
    /// dialect as PostgreSQL's percentile_cont(0.5) (NULLs ignored, an even count averages the
    /// two middle values, no values gives NULL). PostgreSQL uses percentile_cont; SQL Server and
    /// MySQL number the group's non-NULL values with window columns over the input and average
    /// the middle one(s). Results are checked against live databases separately (see the task).
    /// </summary>
    public class MedianTests
    {
        private const DatabaseType SS = DatabaseType.SQLServer;
        private const DatabaseType PG = DatabaseType.PostgreSQL;
        private const DatabaseType MY = DatabaseType.MySQL;

        private static Dictionary<string, object> Summarize(string id, string input, int[] groupBy, string[] groupFns, int[] aggCols, string[] aggFns) =>
            Node(id, "Summarize", "Inputs", new[] { input },
                "GroupByColumnIndexes", groupBy, "GroupByFunctions", groupFns,
                "AggColumnIndexes", aggCols, "AggFunctions", aggFns);

        private static string Value(DatabaseType d, int column) =>
            d == PG ? $"CAST(Column_{column} AS DOUBLE PRECISION)"
            : d == SS ? $"CAST(Column_{column} AS FLOAT)"
            : $"Column_{column}";

        private static string WindowMedian(DatabaseType d, int m, int column) =>
            $"AVG(CASE WHEN median_row_{m} * 2 BETWEEN median_count_{m} AND median_count_{m} + 2 THEN {Value(d, column)} END)";

        private static string Windows(int m, int column, string partition) =>
            $"ROW_NUMBER() OVER ({(partition == null ? "" : "PARTITION BY " + partition + " ")}ORDER BY CASE WHEN Column_{column} IS NULL THEN 1 ELSE 0 END,Column_{column}) AS median_row_{m}," +
            $"COUNT(Column_{column}) OVER ({(partition == null ? "" : "PARTITION BY " + partition)}) AS median_count_{m}";

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void Ungrouped(DatabaseType d)
        {
            var sql = Sql(d, "m", Employees, Summarize("m", "e", new int[0], new string[0], new[] { 2 }, new[] { "6" }));

            if (d == PG)
            {
                Assert.Contains("node_m AS (SELECT percentile_cont(0.5) WITHIN GROUP (ORDER BY CAST(Column_2 AS DOUBLE PRECISION)) AS Column_0 FROM node_e)", sql);
            }
            else
            {
                Assert.Contains($"SELECT {WindowMedian(d, 0, 2)} AS Column_0 FROM (SELECT node_e.*,{Windows(0, 2, null)} FROM ", sql);
                Assert.Contains(") AS table_m", sql);
            }
            Assert.DoesNotContain("GROUP BY", sql);
            Assert.DoesNotContain("PARTITION BY", sql);
        }

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void SeveralMediansMixedWithOtherAggregates(DatabaseType d)
        {
            // group by DeptID; Count, Median ID, Total ID, Median DeptID, Average ID
            var query = BuildQuery(d, Employees,
                Summarize("m", "e", new[] { 2 }, new[] { "1" }, new[] { 0, 0, 0, 2, 0 }, new[] { "1", "6", "2", "6", "5" }));
            var sql = query.GetSql("m");

            if (d == PG)
            {
                Assert.Contains("SELECT Column_2 AS Column_0,COUNT(*) AS Column_1," +
                    "percentile_cont(0.5) WITHIN GROUP (ORDER BY CAST(Column_0 AS DOUBLE PRECISION)) AS Column_2,SUM(Column_0) AS Column_3," +
                    "percentile_cont(0.5) WITHIN GROUP (ORDER BY CAST(Column_2 AS DOUBLE PRECISION)) AS Column_4,AVG(Column_0) AS Column_5 " +
                    "FROM node_e GROUP BY Column_2", sql);
            }
            else
            {
                Assert.Contains($"SELECT Column_2 AS Column_0,COUNT(*) AS Column_1,{WindowMedian(d, 0, 0)} AS Column_2,SUM(Column_0) AS Column_3," +
                    $"{WindowMedian(d, 1, 2)} AS Column_4,{(d == SS ? "AVG(CAST(Column_0 AS FLOAT))" : "AVG(Column_0)")} AS Column_5 " +
                    $"FROM (SELECT node_e.*,{Windows(0, 0, "Column_2")},{Windows(1, 2, "Column_2")} FROM ", sql);
                Assert.EndsWith(") AS table_m GROUP BY Column_2", Body(d, sql));
            }

            var node = Node(query, "m");
            Assert.Equal(new[] { "DeptID", "Count", "Median ID", "Total ID", "Median DeptID", "Average ID" }, node.GetColumns());
            Assert.Equal(new[] { "int", "double", "double", "double", "double", "double" }, node.GetColumnTypes());
        }

        [Theory]
        [InlineData(SS, "Year(Column_3),Column_1")]
        [InlineData(PG, "CAST(EXTRACT(YEAR FROM Column_3) AS INTEGER),Column_1")]
        [InlineData(MY, "Year(Column_3),Column_1")]
        public void PartitionsByEveryGroupExpression(DatabaseType d, string groupBy)
        {
            var sql = Sql(d, "m", Employees, Summarize("m", "e", new[] { 3, 1 }, new[] { "3", "1" }, new[] { 0 }, new[] { "6" }));

            Assert.Contains(" GROUP BY " + groupBy, sql);
            if (d != PG)
            {
                Assert.Contains(Windows(0, 0, groupBy), sql);
            }
        }

        /// <summary>The Summarize body: its CTE (SQL Server / PostgreSQL) or the inline view the fetch reads (MySQL).</summary>
        private static string Body(DatabaseType d, string sql)
        {
            if (d == MY)
            {
                var start = sql.IndexOf(" FROM (", StringComparison.Ordinal) + " FROM (".Length;
                var end = sql.LastIndexOf(") AS results ORDER BY", StringComparison.Ordinal);
                return sql.Substring(start, end - start);
            }
            var cte = sql.IndexOf("node_m AS (", StringComparison.Ordinal) + "node_m AS (".Length;
            var close = sql.IndexOf(")SELECT ", cte, StringComparison.Ordinal);
            return sql.Substring(cte, close - cte);
        }

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void AfterAFilterWithAValue_TheValueIsBoundOnce_InFetchPageAndCount(DatabaseType d)
        {
            var query = BuildQuery(d, Employees, Filter("f", "e", 1, "EqualTo", "O'Brien"),
                Summarize("m", "f", new[] { 2 }, new[] { "1" }, new[] { 0, 0 }, new[] { "6", "1" }));

            foreach (var command in new[] { query.GetCommand("m"), query.GetCommand("m", 0, 10), query.GetRowCountCommand("m") })
            {
                var parameter = Assert.Single(command.Parameters);
                Assert.Equal("@qtp0", parameter.Key);
                Assert.Equal("O'Brien", parameter.Value);
                Assert.Single(Regex.Matches(command.Sql, "@qtp0"));
                Assert.DoesNotContain("O'Brien", command.Sql);
                if (d != PG) Assert.Contains("SELECT node_f.*,ROW_NUMBER() OVER (PARTITION BY Column_2 ", command.Sql);
            }
        }

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void AfterAJoin_AndBeforeASortAndPaging(DatabaseType d)
        {
            // employees joined to departments, median employee ID per department name (column 7),
            // sorted by the median descending, one page.
            var query = BuildQuery(d, Employees, Departments, Join("j", "e", "d", "Inner"),
                Summarize("m", "j", new[] { 7 }, new[] { "1" }, new[] { 0 }, new[] { "6" }),
                Node("s", "Sort", "Inputs", new[] { "m" }, "SortColumns", new[] { "Median ID" }, "SortDirections", new[] { false }));

            var sql = query.GetSql("s", 0, 10);

            Assert.Contains(" GROUP BY Column_7", sql);
            if (d != PG) Assert.Contains("SELECT node_j.*,ROW_NUMBER() OVER (PARTITION BY Column_7 ORDER BY", sql);
            Assert.Contains(d == MY ? "ORDER BY results.Column_1 DESC,SUBSTRING(results.Column_0,1,100) ASC LIMIT 0, 10" : "ORDER BY Column_1 DESC,Column_0 ASC)", sql);
            Assert.Contains("Column_1 AS " + SqlDialect.QuoteIdentifier(d, "Median ID"), sql);
        }

        [Theory]
        [InlineData(SS, 1, "varchar")]
        [InlineData(PG, 3, "datetime")]
        [InlineData(MY, 4, "bit")]
        [InlineData(PG, 5, "xml")]
        public void OnANonNumberColumn_IsRefusedWithAClearMessage(DatabaseType d, int column, string type)
        {
            var query = BuildQuery(d, Employees, Summarize("m", "e", new int[0], new string[0], new[] { column }, new[] { "6" }));

            foreach (var build in new Func<object>[] { () => query.GetSql("m"), () => query.GetCommand("m", 0, 10), () => query.GetRowCountCommand("m") })
            {
                var e = Assert.Throws<QueryDefinitionException>(build);
                Assert.StartsWith("Median needs a column of numbers", e.Message);
                Assert.Contains(type, e.Message);
            }
        }

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void TotalAndAverageOnText_AreLeftToTheDatabase_AsBefore(DatabaseType d)
        {
            var sql = Sql(d, "m", Employees, Summarize("m", "e", new int[0], new string[0], new[] { 1, 1 }, new[] { "2", "5" }));

            Assert.Contains("SUM(Column_1) AS Column_0,AVG(Column_1) AS Column_1", sql);
        }

        [Fact]
        public void PostgreSqlMoney_IsCastThroughNumeric()
        {
            var tables = new List<ITableInfo>
            {
                new MockTableInfo
                {
                    DisplayName = "payments",
                    Columns = new List<IColumnInfo> { new MockColumnInfo { Name = "Amount", DataType = "money" } }
                }
            };
            var json = Json(Table("p", "payments"), Summarize("m", "p", new int[0], new string[0], new[] { 0 }, new[] { "6" }));

            Assert.Contains("ORDER BY CAST(CAST(Column_0 AS NUMERIC) AS DOUBLE PRECISION)", new Query(PG, json, tables).GetSql("m"));
            Assert.Contains("THEN CAST(Column_0 AS FLOAT) END", new Query(SS, json, tables).GetSql("m"));
        }

        [Fact]
        public void TheEngineEnumValueIsSix()
        {
            Assert.Equal(6, (int)AggregationFunction.Median);
            Assert.Equal(new[] { AggregationFunction.Median }, EngineJson.Deserialize<List<AggregationFunction>>("[\"6\"]"));
        }
    }
}
