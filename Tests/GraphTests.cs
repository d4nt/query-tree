using System;
using Xunit;
using QueryTree.Engine;
using System.Collections.Generic;
using static QueryTree.Engine.Tests.EngineTestSupport;

namespace QueryTree.Engine.Tests
{
    /// <summary>Chart nodes ("Bar Chart", "Line Chart", "Pie Chart", "Area Chart", "Scatter Chart"): the axis column, the series, then a scatter chart's colour column.</summary>
    public class GraphTests
    {
        private static Dictionary<string, object> Chart(string type, params object[] settings)
        {
            var node = Node("g", type, "Inputs", new[] { "e" }, "HorizontalAxis", "Hired");
            for (var i = 0; i < settings.Length; i += 2)
            {
                node[(string)settings[i]] = settings[i + 1];
            }
            return node;
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer, "node_g AS (SELECT Column_3 AS Column_0,Column_0 AS Column_1,Column_2 AS Column_2 FROM node_e)", "[Hired]")]
        [InlineData(DatabaseType.PostgreSQL, "node_g AS (SELECT Column_3 AS Column_0,Column_0 AS Column_1,Column_2 AS Column_2 FROM node_e)", "\"Hired\"")]
        [InlineData(DatabaseType.MySQL, "(SELECT Column_3 AS Column_0,Column_0 AS Column_1,Column_2 AS Column_2 FROM (SELECT table_e.", "`Hired`")]
        public void BarChartSeries(DatabaseType d, string definition, string axis)
        {
            var sql = Sql(d, "g", Employees, Chart("Bar Chart", "DataSeriesColumnIndexes", new[] { 0, 2, 99 }));

            Assert.Contains(definition, sql);
            Assert.Contains("Column_0 AS " + axis + ",", sql);
            Assert.EndsWith(d == DatabaseType.MySQL ? "ORDER BY results.Column_0 ASC" : "ORDER BY Column_0 ASC", sql);
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer)]
        [InlineData(DatabaseType.PostgreSQL)]
        [InlineData(DatabaseType.MySQL)]
        public void LineChartFromValues1SortsByTheAxis(DatabaseType d)
        {
            var query = BuildQuery(d, Employees, Chart("Line Chart", "DataSeriesColumnIndexes", new int[0], "Values1", "DeptID"));

            Assert.Contains("SELECT Column_3 AS Column_0,Column_2 AS Column_1 FROM ", query.GetSql("g"));
            Assert.Equal(new[] { "Hired", "DeptID" }, Node(query, "g").GetColumns());
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer)]
        [InlineData(DatabaseType.PostgreSQL)]
        [InlineData(DatabaseType.MySQL)]
        [InlineData(DatabaseType.Snowflake)]
        public void AreaChartIsQueriedLikeALineChart(DatabaseType d)
        {
            var series = new object[] { "DataSeriesColumnIndexes", new[] { 0, 2 } };
            var line = Sql(d, "g", Employees, Chart("Line Chart", series));

            Assert.Contains("SELECT Column_3 AS Column_0,Column_0 AS Column_1,Column_2 AS Column_2 FROM ", line);
            // Stacked only affects drawing.
            foreach (var stacked in new object[] { true, false, null })
            {
                Assert.Equal(line, Sql(d, "g", Employees, Chart("Area Chart", "DataSeriesColumnIndexes", new[] { 0, 2 }, "Stacked", stacked)));
            }
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer)]
        [InlineData(DatabaseType.PostgreSQL)]
        [InlineData(DatabaseType.MySQL)]
        [InlineData(DatabaseType.Snowflake)]
        public void ScatterChartReturnsTheColourColumnLast(DatabaseType d)
        {
            var query = BuildQuery(d, Employees, Chart("Scatter Chart", "HorizontalAxis", "ID", "DataSeriesColumnIndexes", new[] { 2, 0 }, "ColorColumnIndex", 1));

            Assert.Contains("SELECT Column_0 AS Column_0,Column_2 AS Column_1,Column_0 AS Column_2,Column_1 AS Column_3 FROM ", query.GetSql("g"));
            Assert.True(Node(query, "g").IsConfigured());
            Assert.Equal(new[] { "ID", "DeptID", "ID", "Name" }, Node(query, "g").GetColumns());
            Assert.Equal(new[] { "int", "int", "int", "varchar" }, Node(query, "g").GetColumnTypes());
        }

        [Theory]
        [InlineData("Scatter Chart", null)]
        [InlineData("Scatter Chart", -1)]
        [InlineData("Scatter Chart", 99)] // the input lost columns since the report was saved
        [InlineData("Bar Chart", 1)] // only scatter charts colour by a column
        public void NoColourColumn(string type, object color)
        {
            var query = BuildQuery(DatabaseType.PostgreSQL, Employees,
                Chart(type, "HorizontalAxis", "ID", "DataSeriesColumnIndexes", new[] { 2 }, "ColorColumnIndex", color));

            Assert.Equal(new[] { "ID", "DeptID" }, Node(query, "g").GetColumns());
            Assert.Equal(new[] { "int", "int" }, Node(query, "g").GetColumnTypes());
            Assert.Contains("SELECT Column_0 AS Column_0,Column_2 AS Column_1 FROM ", query.GetSql("g"));
        }

        [Fact]
        public void Metadata()
        {
            var query = BuildQuery(DatabaseType.MySQL, Employees,
                Chart("Pie Chart", "DataSeriesColumnIndexes", new[] { 2 }),
                Node("values", "Bar Chart", "Inputs", new[] { "e" }, "HorizontalAxis", "Name", "DataSeriesColumnIndexes", new int[0], "Values1", "ID"),
                Node("noAxis", "Bar Chart", "Inputs", new[] { "e" }, "HorizontalAxis", "Gone", "DataSeriesColumnIndexes", new[] { 0 }),
                Node("orphan", "Bar Chart", "Inputs", new string[0], "DataSeriesColumnIndexes", new int[0]));

            var pie = Node(query, "g");
            Assert.True(pie.IsConfigured());
            Assert.Equal(new[] { "Hired", "DeptID" }, pie.GetColumns());
            Assert.Equal(new[] { "datetime", "int" }, pie.GetColumnTypes());

            Assert.Equal(new[] { "varchar", "int" }, Node(query, "values").GetColumnTypes());
            Assert.False(Node(query, "noAxis").IsConfigured());
            Assert.Empty(Node(query, "orphan").GetColumns());
            Assert.Empty(Node(query, "orphan").GetColumnTypes());
        }
    }
}
