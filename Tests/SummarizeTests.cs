using System;
using Xunit;
using QueryTree.Engine;
using System.Collections.Generic;

namespace QueryTree.Engine.Tests
{
    public class SummarizeTests
    {
        private string NodesJson
		{
			get
			{
				return @"[
                    {
                        ""Id"": ""1"",
                        ""Type"": ""Data Table"",
                        ""Table"": ""employees""
                    }," +
                    // Count Aggregation
                    @"{
                        ""Id"": ""2"",
                        ""Inputs"": [""1""],
                        ""Type"": ""Summarize"",
                        ""GroupByColumnIndexes"": [],
                        ""AggColumnIndexes"": [],
                        ""GroupByFunctions"": [],
                        ""AggFunctions"": [""1""]
                    }," +
                    // Sum Aggregation
                    @"{
                        ""Id"": ""3"",
                        ""Inputs"": [""1""],
                        ""Type"": ""Summarize"",
                        ""GroupByColumnIndexes"": [],
                        ""AggColumnIndexes"": [""1""],
                        ""GroupByFunctions"": [],
                        ""AggFunctions"": [""2""]
                    }
                ]";
			}
		}

		private List<ITableInfo> DatabaseInfo
		{
			get
			{
				return new List<ITableInfo>()
				{
					new MockTableInfo()
					{
						DisplayName = "employees",
						Columns = new List<IColumnInfo>()
						{
							new MockColumnInfo() { DataType = "int", Name = "ID" },
							new MockColumnInfo() { DataType = "varchar", Name = "Name" }
						}
					}
				};
			}
		}

        [Fact]
        public void TestCount()
        {
            var query = new Query(
                DatabaseType.SQLServer,
                NodesJson,
                DatabaseInfo);

            var sql = query.GetSql("2");

            Assert.True(sql.Contains("SELECT COUNT(*) AS Column_0"), "SQL Value was: " + sql);
        }

        [Fact]
        public void TestSum()
        {
            var query = new Query(
                DatabaseType.SQLServer,
                NodesJson,
                DatabaseInfo);

            var sql = query.GetSql("3");

            Assert.True(sql.Contains("SELECT SUM(Column_1) AS Column_0"), "SQL Value was: " + sql);
        }

        [Fact]
        public void TestCountAddsAnAdditionalColumnToTheSelectList()
        {
            var query = new Query(
                DatabaseType.MySQL,
                NodesJson,
                DatabaseInfo);

            var sql = query.GetSql("2");

            Assert.True(sql.StartsWith("SELECT Column_0 AS `Count` FROM"), "SQL Value was: " + sql);
        }
    
        [Theory]
        [InlineData(DatabaseType.SQLServer, "Month(Column_1)", "Year(Column_1)")]
        [InlineData(DatabaseType.MySQL, "Month(Column_1)", "Year(Column_1)")]
        [InlineData(DatabaseType.PostgreSQL, "CAST(EXTRACT(MONTH FROM Column_1) AS INTEGER)", "CAST(EXTRACT(YEAR FROM Column_1) AS INTEGER)")]
        public void TestGroupByMonthAndYear_UsesTheDialectsDateFunctions(DatabaseType type, string month, string year)
        {
            var nodes = @"[
                { ""Id"": ""1"", ""Type"": ""Data Table"", ""Table"": ""orders"" },
                { ""Id"": ""2"", ""Inputs"": [""1""], ""Type"": ""Summarize"",
                  ""GroupByColumnIndexes"": [1, 1], ""GroupByFunctions"": [""2"", ""3""],
                  ""AggFunctions"": [""1""], ""AggColumnIndexes"": [0] }
            ]";
            var tables = new List<ITableInfo>
            {
                new MockTableInfo
                {
                    DisplayName = "orders",
                    Columns = new List<IColumnInfo>
                    {
                        new MockColumnInfo { DataType = "int", Name = "ID" },
                        new MockColumnInfo { DataType = "date", Name = "OrderDate" }
                    }
                }
            };

            var sql = new Query(type, nodes, tables).GetSql("2");

            Assert.Contains(month + " AS Column_0", sql);
            Assert.Contains(year + " AS Column_1", sql);
            Assert.Contains("GROUP BY " + month + "," + year, sql);
        }
}
}