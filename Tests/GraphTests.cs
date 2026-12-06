using System;
using Xunit;
using QueryTree.Engine;
using System.Collections.Generic;
using static QueryTree.Engine.Tests.EngineTestSupport;

namespace QueryTree.Engine.Tests
{
    /// <summary>Chart nodes ("Bar Chart" / "Line Chart" / "Pie Chart"): the axis column then the series.</summary>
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
            Assert.EndsWith(d == DatabaseType.MySQL ? "ORDER BY Column_0 ASC) AS results" : "ORDER BY Column_0 ASC", sql);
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
