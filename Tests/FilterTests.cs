using System;
using Xunit;
using QueryTree.Engine;
using System.Collections.Generic;

namespace QueryTree.Engine.Tests
{
    public class FilterTests
    {
        private string NodesJsonGreaterThan
		{
			get
			{
				return @"[
                    {
                        ""Id"": ""1"",
                        ""Type"": ""Data Table"",
                        ""Table"": ""employees""
                    },
                    {
                        ""Id"": ""2"",
                        ""Inputs"": [""1""],
                        ""Type"": ""Filter"",
                        ""FilterColumnIndex"": 0,
                        ""Operator"": ""GreaterThan"",
                        ""FilterValue1"": 5
                    }
                ]";
			}
		}

		private string NodesJsonLessThan
		{
			get
			{
				return @"[
                    {
                        ""Id"": ""1"",
                        ""Type"": ""Data Table"",
                        ""Table"": ""employees""
                    },
                    {
                        ""Id"": ""2"",
                        ""Inputs"": [""1""],
                        ""Type"": ""Filter"",
                        ""FilterColumnIndex"": 1,
                        ""Operator"": ""LessThanOrEqualTo"",
                        ""FilterValue1"": ""m""
                    }
                ]";
			}
		}

		private string NodesJsonComparisonColumn
		{
			get
			{
				return @"[
                    {
                        ""Id"": ""1"",
                        ""Type"": ""Data Table"",
                        ""Table"": ""employees""
                    },
                    {
                        ""Id"": ""2"",
                        ""Inputs"": [""1""],
                        ""Type"": ""Filter"",
                        ""FilterColumnIndex"": 1,
                        ""Operator"": ""EqualTo"",
                        ""FilterCompareColumnIndex"": ""2""
                    }
                ]";
			}
		}

		private string NodesJsonBoolNotEqual
		{
			get
			{
				return @"[
                    {
                        ""Id"": ""1"",
                        ""Type"": ""Data Table"",
                        ""Table"": ""employees""
                    },
                    {
                        ""Id"": ""2"",
                        ""Inputs"": [""1""],
                        ""Type"": ""Filter"",
                        ""FilterColumnIndex"": 3,
                        ""Operator"": ""DoesNotEqual"",
                        ""FilterValue1"": ""0""
                    }
                ]";
			}
		}
		
		private string NodesJsonGreaterThanDate
		{
			get
			{
				return @"[
                    {
                        ""Id"": ""1"",
                        ""Type"": ""Data Table"",
                        ""Table"": ""employees""
                    },
                    {
                        ""Id"": ""2"",
                        ""Inputs"": [""1""],
                        ""Type"": ""Filter"",
                        ""FilterColumnIndex"": 4,
                        ""Operator"": ""GreaterThan"",
                        ""FilterValue1"": ""2017-01-01 00:00""
                    }
                ]";
			}
		}

		private string NodesJsonLastNDays
		{
			get
			{
				return @"[
                    {
                        ""Id"": ""1"",
                        ""Type"": ""Data Table"",
                        ""Table"": ""employees""
                    },
                    {
                        ""Id"": ""2"",
                        ""Inputs"": [""1""],
                        ""Type"": ""Filter"",
                        ""FilterColumnIndex"": 4,
                        ""Operator"": ""LastNDays"",
                        ""FilterValue1"": ""365""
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
							new MockColumnInfo() { DataType = "varchar", Name = "Name" },
							new MockColumnInfo() { DataType = "varchar", Name = "Description" },
							new MockColumnInfo() { DataType = "boolean", Name = "IsActive" },
							new MockColumnInfo() { DataType = "timestamp", Name = "CreatedAt" }
						}
					}
				};
			}
		}

		[Fact]
		public void TestGreaterThan()
		{
			var query = new Query(
				DatabaseType.MySQL,
				NodesJsonGreaterThan,
				DatabaseInfo);

			var sql = query.GetSql("2");

			Assert.True(sql.Contains("Column_0 > 5"), "SQL Value was: " + sql);
		}

		[Fact]
		public void TestLessThanOrEqualTo()
		{
			var query = new Query(
				DatabaseType.MySQL,
				NodesJsonLessThan,
				DatabaseInfo);

			var sql = query.GetSql("2");
			Assert.True(sql.Contains("Column_1 <= 'm'"), "SQL Value was: " + sql);
		}

		[Fact]
		public void TestComparisonColumn()
		{
			var query = new Query(
				DatabaseType.MySQL,
				NodesJsonComparisonColumn,
				DatabaseInfo);

			var sql = query.GetSql("2");
			Assert.True(sql.Contains("node_1.Column_1 = node_1.Column_2"), "SQL Value was: " + sql);
		}

		[Fact]
		public void TestPostgresBoolNotEqual()
		{
			var query = new Query(
				DatabaseType.PostgreSQL,
				NodesJsonBoolNotEqual,
				DatabaseInfo);

			var sql = query.GetSql("2");
			Assert.True(sql.Contains("node_1.Column_3 <> FALSE"), "SQL Value was: " + sql);
		}


		[Fact]
		public void TestTimestampGreaterThan()
		{
			var query = new Query(
				DatabaseType.MySQL,
				NodesJsonGreaterThanDate,
				DatabaseInfo);

			var sql = query.GetSql("2");
			Assert.True(sql.Contains("node_1.Column_4 > '2017-01-01 00:00'"), "SQL Value was: " + sql);
		}

		[Fact]
		public void TestLastNDays()
		{
			var query = new Query(
				DatabaseType.MySQL,
				NodesJsonLastNDays,
				DatabaseInfo);

			var sql = query.GetSql("2");
			Assert.True(sql.Contains("DATEDIFF(node_1.Column_4 , NOW()) BETWEEN -365 AND -1"), "SQL Value was: " + sql);
		}

		private string NodesJsonDateOperator(string op)
		{
			return @"[
                    {
                        ""Id"": ""1"",
                        ""Type"": ""Data Table"",
                        ""Table"": ""employees""
                    },
                    {
                        ""Id"": ""2"",
                        ""Inputs"": [""1""],
                        ""Type"": ""Filter"",
                        ""FilterColumnIndex"": 4,
                        ""Operator"": """ + op + @""",
                        ""FilterValue1"": """"
                    }
                ]";
		}

		// The relative date operators that take no value: Next24Hours and its neighbours, pinned
		// per dialect so a change to one window can't silently shift another. "Last" windows lie
		// before now and "Next" windows after it (DATEDIFF(a, b) is a - b in MySQL). The 24-hour
		// windows are exact ranges: hour arithmetic (DATEDIFF(h) / TIMESTAMPDIFF) rounds, so a row
		// 40 minutes ahead would count as "in the last 24 hours".
		[Theory]
		[InlineData(DatabaseType.SQLServer, "Last24Hours", "node_1.Column_4  BETWEEN DATEADD(hour, -24, GETDATE()) AND GETDATE()")]
		[InlineData(DatabaseType.PostgreSQL, "Last24Hours", "node_1.Column_4  BETWEEN NOW() - INTERVAL '24 hours' AND NOW()")]
		[InlineData(DatabaseType.MySQL, "Last24Hours", "node_1.Column_4  BETWEEN NOW() - INTERVAL 24 HOUR AND NOW()")]
		[InlineData(DatabaseType.SQLServer, "Next24Hours", "node_1.Column_4  BETWEEN GETDATE() AND DATEADD(hour, 24, GETDATE())")]
		[InlineData(DatabaseType.PostgreSQL, "Next24Hours", "node_1.Column_4  BETWEEN NOW() AND NOW() + INTERVAL '24 hours'")]
		[InlineData(DatabaseType.MySQL, "Next24Hours", "node_1.Column_4  BETWEEN NOW() AND NOW() + INTERVAL 24 HOUR")]
		[InlineData(DatabaseType.SQLServer, "Last7Days", "DATEDIFF(d, GETDATE(), node_1.Column_4 ) BETWEEN -7 AND -1")]
		[InlineData(DatabaseType.PostgreSQL, "Last7Days", "node_1.Column_4 ::date - NOW()::date BETWEEN -7 AND -1")]
		[InlineData(DatabaseType.MySQL, "Last7Days", "DATEDIFF(node_1.Column_4 , NOW()) BETWEEN -7 AND -1")]
		[InlineData(DatabaseType.SQLServer, "Next7Days", "DATEDIFF(d, GETDATE(), node_1.Column_4 ) BETWEEN 0 AND 6")]
		[InlineData(DatabaseType.PostgreSQL, "Next7Days", "node_1.Column_4 ::date - NOW()::date BETWEEN 0 AND 6")]
		[InlineData(DatabaseType.MySQL, "Next7Days", "DATEDIFF(node_1.Column_4 , NOW()) BETWEEN 0 AND 6")]
		[InlineData(DatabaseType.SQLServer, "Last90Days", "DATEDIFF(d, GETDATE(), node_1.Column_4 ) BETWEEN -90 AND -1")]
		[InlineData(DatabaseType.PostgreSQL, "Last90Days", "node_1.Column_4 ::date - NOW()::date BETWEEN -90 AND -1")]
		[InlineData(DatabaseType.MySQL, "Last90Days", "DATEDIFF(node_1.Column_4 , NOW()) BETWEEN -90 AND -1")]
		[InlineData(DatabaseType.SQLServer, "Next90Days", "DATEDIFF(d, GETDATE(), node_1.Column_4 ) BETWEEN 0 AND 89")]
		[InlineData(DatabaseType.PostgreSQL, "Next90Days", "node_1.Column_4 ::date - NOW()::date BETWEEN 0 AND 89")]
		[InlineData(DatabaseType.MySQL, "Next90Days", "DATEDIFF(node_1.Column_4 , NOW()) BETWEEN 0 AND 89")]
		public void TestRelativeDateOperators(DatabaseType databaseType, string op, string expectedCondition)
		{
			var query = new Query(
				databaseType,
				NodesJsonDateOperator(op),
				DatabaseInfo);

			var sql = query.GetSql("2");
			Assert.True(sql.Contains("WHERE " + expectedCondition), "SQL Value was: " + sql);
		}
    }
}
