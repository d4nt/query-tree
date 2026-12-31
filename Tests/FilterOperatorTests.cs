using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static QueryTree.Engine.Tests.EngineTestSupport;

namespace QueryTree.Engine.Tests
{
    /// <summary>
    /// The WHERE clause every <see cref="FilterOperator"/> generates, per dialect. Comparison,
    /// LIKE and empty operators filter employees.Name (varchar, column 1) by "Sm"; the relative
    /// date operators filter employees.Hired (datetime, column 3), "N days" ones with N = 10.
    /// </summary>
    public class FilterOperatorTests
    {
        private const DatabaseType SS = DatabaseType.SQLServer;
        private const DatabaseType PG = DatabaseType.PostgreSQL;
        private const DatabaseType MY = DatabaseType.MySQL;

        private const string Text = "node_e.Column_1 ";
        private const string Date = "node_e.Column_3 ";

        /// <summary>(operator, dialect, expected WHERE condition, bound value or null when the operator takes none).</summary>
        private static readonly (FilterOperator Op, DatabaseType Dialect, string Where, string Value)[] Cases =
        {
            (FilterOperator.EqualTo, SS, Text + "COLLATE Latin1_General_CI_AS = N'Sm'", "Sm"),
            (FilterOperator.EqualTo, PG, "LOWER(" + Text + ")= LOWER('Sm')", "Sm"),
            (FilterOperator.EqualTo, MY, Text + "= 'Sm'", "Sm"),

            (FilterOperator.DoesNotEqual, SS, Text + "COLLATE Latin1_General_CI_AS <> N'Sm'", "Sm"),
            (FilterOperator.DoesNotEqual, PG, "LOWER(" + Text + ")<> LOWER('Sm')", "Sm"),
            (FilterOperator.DoesNotEqual, MY, Text + "<> 'Sm'", "Sm"),

            (FilterOperator.GreaterThan, SS, Text + "COLLATE Latin1_General_CI_AS > N'Sm'", "Sm"),
            (FilterOperator.GreaterThan, PG, "LOWER(" + Text + ")> LOWER('Sm')", "Sm"),
            (FilterOperator.GreaterThan, MY, Text + "> 'Sm'", "Sm"),

            (FilterOperator.GreaterThanOrEqualTo, SS, Text + "COLLATE Latin1_General_CI_AS >= N'Sm'", "Sm"),
            (FilterOperator.GreaterThanOrEqualTo, PG, "LOWER(" + Text + ")>= LOWER('Sm')", "Sm"),
            (FilterOperator.GreaterThanOrEqualTo, MY, Text + ">= 'Sm'", "Sm"),

            (FilterOperator.LessThan, SS, Text + "COLLATE Latin1_General_CI_AS < N'Sm'", "Sm"),
            (FilterOperator.LessThan, PG, "LOWER(" + Text + ")< LOWER('Sm')", "Sm"),
            (FilterOperator.LessThan, MY, Text + "< 'Sm'", "Sm"),

            (FilterOperator.LessThanOrEqualTo, SS, Text + "COLLATE Latin1_General_CI_AS <= N'Sm'", "Sm"),
            (FilterOperator.LessThanOrEqualTo, PG, "LOWER(" + Text + ")<= LOWER('Sm')", "Sm"),
            (FilterOperator.LessThanOrEqualTo, MY, Text + "<= 'Sm'", "Sm"),

            (FilterOperator.StartsWith, SS, Text + "COLLATE Latin1_General_CI_AS LIKE N'Sm%'", "Sm%"),
            (FilterOperator.StartsWith, PG, Text + "ILIKE 'Sm%'", "Sm%"),
            (FilterOperator.StartsWith, MY, Text + "LIKE 'Sm%'", "Sm%"),

            (FilterOperator.EndsWith, SS, Text + "COLLATE Latin1_General_CI_AS LIKE N'%Sm'", "%Sm"),
            (FilterOperator.EndsWith, PG, Text + "ILIKE '%Sm'", "%Sm"),
            (FilterOperator.EndsWith, MY, Text + "LIKE '%Sm'", "%Sm"),

            (FilterOperator.Contains, SS, Text + "COLLATE Latin1_General_CI_AS LIKE N'%Sm%'", "%Sm%"),
            (FilterOperator.Contains, PG, Text + "ILIKE '%Sm%'", "%Sm%"),
            (FilterOperator.Contains, MY, Text + "LIKE '%Sm%'", "%Sm%"),

            (FilterOperator.DoesNotContain, SS, Text + "COLLATE Latin1_General_CI_AS NOT LIKE N'%Sm%'", "%Sm%"),
            (FilterOperator.DoesNotContain, PG, Text + "NOT ILIKE '%Sm%'", "%Sm%"),
            (FilterOperator.DoesNotContain, MY, Text + "NOT LIKE '%Sm%'", "%Sm%"),

            (FilterOperator.IsEmpty, SS, Text + "COLLATE Latin1_General_CI_AS IS NULL", null),
            (FilterOperator.IsEmpty, PG, Text + "IS NULL", null),
            (FilterOperator.IsEmpty, MY, Text + "IS NULL", null),

            (FilterOperator.IsNotEmpty, SS, Text + "COLLATE Latin1_General_CI_AS IS NOT NULL", null),
            (FilterOperator.IsNotEmpty, PG, Text + "IS NOT NULL", null),
            (FilterOperator.IsNotEmpty, MY, Text + "IS NOT NULL", null),

            (FilterOperator.Last24Hours, SS, Date + " BETWEEN DATEADD(hour, -24, GETDATE()) AND GETDATE()", null),
            (FilterOperator.Last24Hours, PG, Date + " BETWEEN NOW() - INTERVAL '24 hours' AND NOW()", null),
            (FilterOperator.Last24Hours, MY, Date + " BETWEEN NOW() - INTERVAL 24 HOUR AND NOW()", null),

            (FilterOperator.Next24Hours, SS, Date + " BETWEEN GETDATE() AND DATEADD(hour, 24, GETDATE())", null),
            (FilterOperator.Next24Hours, PG, Date + " BETWEEN NOW() AND NOW() + INTERVAL '24 hours'", null),
            (FilterOperator.Next24Hours, MY, Date + " BETWEEN NOW() AND NOW() + INTERVAL 24 HOUR", null),

            (FilterOperator.Last7Days, SS, "DATEDIFF(d, GETDATE(), " + Date + ") BETWEEN -7 AND -1", null),
            (FilterOperator.Last7Days, PG, Date + "::date - NOW()::date BETWEEN -7 AND -1", null),
            (FilterOperator.Last7Days, MY, "DATEDIFF(" + Date + ", NOW()) BETWEEN -7 AND -1", null),

            (FilterOperator.Next7Days, SS, "DATEDIFF(d, GETDATE(), " + Date + ") BETWEEN 0 AND 6", null),
            (FilterOperator.Next7Days, PG, Date + "::date - NOW()::date BETWEEN 0 AND 6", null),
            (FilterOperator.Next7Days, MY, "DATEDIFF(" + Date + ", NOW()) BETWEEN 0 AND 6", null),

            (FilterOperator.ThisMonth, SS, "(MONTH(" + Date + ") + 12 * YEAR(" + Date + ")) - (MONTH(GETDATE()) + 12 * YEAR(GETDATE())) = 0", null),
            (FilterOperator.ThisMonth, PG, "(EXTRACT(MONTH FROM " + Date + ") + 12 * EXTRACT(YEAR FROM " + Date + ")) - (EXTRACT(MONTH FROM NOW()) + 12 * EXTRACT(YEAR FROM NOW())) = 0", null),
            (FilterOperator.ThisMonth, MY, "(MONTH(" + Date + ") + 12 * YEAR(" + Date + ")) - (MONTH(NOW()) + 12 * YEAR(NOW())) = 0", null),

            (FilterOperator.NextMonth, SS, "(MONTH(" + Date + ") + 12 * YEAR(" + Date + ")) - (MONTH(GETDATE()) + 12 * YEAR(GETDATE())) = 1", null),
            (FilterOperator.NextMonth, PG, "(EXTRACT(MONTH FROM " + Date + ") + 12 * EXTRACT(YEAR FROM " + Date + ")) - (EXTRACT(MONTH FROM NOW()) + 12 * EXTRACT(YEAR FROM NOW())) = 1", null),
            (FilterOperator.NextMonth, MY, "(MONTH(" + Date + ") + 12 * YEAR(" + Date + ")) - (MONTH(NOW()) + 12 * YEAR(NOW())) = 1", null),

            (FilterOperator.LastMonth, SS, "(MONTH(" + Date + ") + 12 * YEAR(" + Date + ")) - (MONTH(GETDATE()) + 12 * YEAR(GETDATE())) = -1", null),
            (FilterOperator.LastMonth, PG, "(EXTRACT(MONTH FROM " + Date + ") + 12 * EXTRACT(YEAR FROM " + Date + ")) - (EXTRACT(MONTH FROM NOW()) + 12 * EXTRACT(YEAR FROM NOW())) = -1", null),
            (FilterOperator.LastMonth, MY, "(MONTH(" + Date + ") + 12 * YEAR(" + Date + ")) - (MONTH(NOW()) + 12 * YEAR(NOW())) = -1", null),

            (FilterOperator.Last90Days, SS, "DATEDIFF(d, GETDATE(), " + Date + ") BETWEEN -90 AND -1", null),
            (FilterOperator.Last90Days, PG, Date + "::date - NOW()::date BETWEEN -90 AND -1", null),
            (FilterOperator.Last90Days, MY, "DATEDIFF(" + Date + ", NOW()) BETWEEN -90 AND -1", null),

            (FilterOperator.Next90Days, SS, "DATEDIFF(d, GETDATE(), " + Date + ") BETWEEN 0 AND 89", null),
            (FilterOperator.Next90Days, PG, Date + "::date - NOW()::date BETWEEN 0 AND 89", null),
            (FilterOperator.Next90Days, MY, "DATEDIFF(" + Date + ", NOW()) BETWEEN 0 AND 89", null),

            (FilterOperator.LastNDays, SS, "DATEDIFF(d, GETDATE(), " + Date + ") BETWEEN -10 AND -1", null),
            (FilterOperator.LastNDays, PG, Date + "::date - NOW()::date BETWEEN -10 AND -1", null),
            (FilterOperator.LastNDays, MY, "DATEDIFF(" + Date + ", NOW()) BETWEEN -10 AND -1", null),

            (FilterOperator.NextNDays, SS, "DATEDIFF(d, GETDATE(), " + Date + ") BETWEEN 0 AND 9", null),
            (FilterOperator.NextNDays, PG, Date + "::date - NOW()::date BETWEEN 0 AND 9", null),
            (FilterOperator.NextNDays, MY, "DATEDIFF(" + Date + ", NOW()) BETWEEN 0 AND 9", null),
        };

        public static IEnumerable<object[]> OperatorCases() =>
            Cases.Select(c => new object[] { c.Op, c.Dialect, c.Where, c.Value });

        private static bool IsDateOperator(FilterOperator op) => op >= FilterOperator.Last24Hours;

        private static object[] Nodes(FilterOperator op, bool caseSensitive = false)
        {
            var column = IsDateOperator(op) ? 3 : 1;
            var value = op == FilterOperator.LastNDays || op == FilterOperator.NextNDays ? "10" : IsDateOperator(op) ? "" : "Sm";
            return new object[] { Employees, Filter("f", "e", column, op.ToString(), value, caseSensitive) };
        }

        /// <summary>The filter node's condition: after "WHERE " up to the end of its CTE (SQL Server,
        /// PostgreSQL) or of its inline view (MySQL).</summary>
        internal static string Where(string sql)
        {
            var start = sql.IndexOf("WHERE ", StringComparison.Ordinal);
            Assert.True(start >= 0, "No WHERE in: " + sql);
            start += "WHERE ".Length;
            var end = sql.IndexOf(")SELECT ", start, StringComparison.Ordinal);
            if (end < 0) end = sql.IndexOf(") AS results ORDER BY ", start, StringComparison.Ordinal);
            Assert.True(end >= 0, "Unterminated WHERE in: " + sql);
            return sql.Substring(start, end - start);
        }

        [Fact]
        public void EveryOperatorHasACasePerDialect()
        {
            var missing =
                from op in Enum.GetValues(typeof(FilterOperator)).Cast<FilterOperator>()
                from d in Dialects
                where !Cases.Any(c => c.Op == op && c.Dialect == d)
                select op + "/" + d;

            Assert.Empty(missing);
            Assert.Equal(Cases.Length, Cases.Select(c => (c.Op, c.Dialect)).Distinct().Count());
        }

        [Theory]
        [MemberData(nameof(OperatorCases))]
        public void DisplayedSql(FilterOperator op, DatabaseType dialect, string where, string value)
        {
            var sql = BuildQuery(dialect, Nodes(op)).GetSql("f");

            Assert.Equal(where, Where(sql));
        }

        [Theory]
        [MemberData(nameof(OperatorCases))]
        public void ExecutedSqlBindsTheValue(FilterOperator op, DatabaseType dialect, string where, string value)
        {
            var command = BuildQuery(dialect, Nodes(op)).GetCommand("f");

            if (value == null)
            {
                Assert.Empty(command.Parameters);
                Assert.Equal(where, Where(command.Sql));
            }
            else
            {
                var parameter = Assert.Single(command.Parameters);
                Assert.Equal("@qtp0", parameter.Key);
                Assert.Equal(value, parameter.Value);
                Assert.Equal(where.Replace(SqlDialect.StringLiteral(dialect, value), "@qtp0"), Where(command.Sql));
            }
        }

        [Theory]
        [MemberData(nameof(OperatorCases))]
        public void RowCountSqlHasTheSameCondition(FilterOperator op, DatabaseType dialect, string where, string value)
        {
            var sql = BuildQuery(dialect, Nodes(op)).GetRowCountSql("f");

            Assert.Contains("WHERE " + where, sql);
            Assert.StartsWith(dialect == MY ? "SELECT COUNT(*) FROM (" : "WITH node_e AS (", sql);
        }

        // ------------------------------------------------------------------ plain date columns

        /// <summary>
        /// On a column with no time the 24-hour operators keep the literal window (the date counts
        /// as midnight), not whole days: "next 24 hours" finds tomorrow's rows and not today's.
        /// The day operators are the ones that include today.
        /// </summary>
        [Theory]
        [InlineData(SS, "date", FilterOperator.Last24Hours, "node_c.Column_0  BETWEEN DATEADD(hour, -24, GETDATE()) AND GETDATE()")]
        [InlineData(SS, "date", FilterOperator.Next24Hours, "node_c.Column_0  BETWEEN GETDATE() AND DATEADD(hour, 24, GETDATE())")]
        [InlineData(PG, "date", FilterOperator.Last24Hours, "node_c.Column_0  BETWEEN NOW() - INTERVAL '24 hours' AND NOW()")]
        [InlineData(PG, "date", FilterOperator.Next24Hours, "node_c.Column_0  BETWEEN NOW() AND NOW() + INTERVAL '24 hours'")]
        [InlineData(MY, "date", FilterOperator.Last24Hours, "node_c.Column_0  BETWEEN NOW() - INTERVAL 24 HOUR AND NOW()")]
        [InlineData(MY, "date", FilterOperator.Next24Hours, "node_c.Column_0  BETWEEN NOW() AND NOW() + INTERVAL 24 HOUR")]
        [InlineData(DatabaseType.Snowflake, "DATE", FilterOperator.Last24Hours, "node_c.Column_0  BETWEEN DATEADD(hour, -24, CURRENT_TIMESTAMP()) AND CURRENT_TIMESTAMP()")]
        [InlineData(DatabaseType.Snowflake, "DATE", FilterOperator.Next24Hours, "node_c.Column_0  BETWEEN CURRENT_TIMESTAMP() AND DATEADD(hour, 24, CURRENT_TIMESTAMP())")]
        public void TwentyFourHoursOnADateColumnIsTheLiteralWindow(DatabaseType dialect, string dateType, FilterOperator op, string where)
        {
            var tables = new List<ITableInfo>
            {
                new MockTableInfo
                {
                    DisplayName = "calendar",
                    Columns = new List<IColumnInfo> { new MockColumnInfo { Name = "Day", DataType = dateType } },
                },
            };
            var query = new Query(dialect, Json(Table("c", "calendar"), Filter("f", "c", 0, op.ToString(), "")), tables);

            Assert.Contains("WHERE " + where + ")", query.GetSql("f"));
        }

        // ------------------------------------------------------------------ case sensitivity

        [Theory]
        [InlineData(SS, FilterOperator.EqualTo, Text + "COLLATE Latin1_General_CS_AS = N'Sm'")]
        [InlineData(PG, FilterOperator.EqualTo, Text + "= 'Sm'")]
        [InlineData(MY, FilterOperator.EqualTo, "BINARY " + Text + "= 'Sm'")]
        [InlineData(SS, FilterOperator.GreaterThan, Text + "COLLATE Latin1_General_CS_AS > N'Sm'")]
        [InlineData(PG, FilterOperator.GreaterThan, Text + "> 'Sm'")]
        [InlineData(MY, FilterOperator.GreaterThan, "BINARY " + Text + "> 'Sm'")]
        [InlineData(SS, FilterOperator.StartsWith, Text + "COLLATE Latin1_General_CS_AS LIKE N'Sm%'")]
        [InlineData(PG, FilterOperator.StartsWith, Text + "LIKE 'Sm%'")]
        [InlineData(MY, FilterOperator.StartsWith, "BINARY " + Text + "LIKE 'Sm%'")]
        [InlineData(SS, FilterOperator.EndsWith, Text + "COLLATE Latin1_General_CS_AS LIKE N'%Sm'")]
        [InlineData(PG, FilterOperator.EndsWith, Text + "LIKE '%Sm'")]
        [InlineData(MY, FilterOperator.EndsWith, "BINARY " + Text + "LIKE '%Sm'")]
        [InlineData(SS, FilterOperator.Contains, Text + "COLLATE Latin1_General_CS_AS LIKE N'%Sm%'")]
        [InlineData(PG, FilterOperator.Contains, Text + "LIKE '%Sm%'")]
        [InlineData(MY, FilterOperator.Contains, "BINARY " + Text + "LIKE '%Sm%'")]
        [InlineData(SS, FilterOperator.DoesNotContain, Text + "COLLATE Latin1_General_CS_AS NOT LIKE N'%Sm%'")]
        [InlineData(PG, FilterOperator.DoesNotContain, Text + "NOT LIKE '%Sm%'")]
        [InlineData(MY, FilterOperator.DoesNotContain, "BINARY " + Text + "NOT LIKE '%Sm%'")]
        [InlineData(SS, FilterOperator.IsEmpty, Text + "COLLATE Latin1_General_CS_AS IS NULL")]
        [InlineData(PG, FilterOperator.IsEmpty, Text + "IS NULL")]
        [InlineData(MY, FilterOperator.IsEmpty, "BINARY " + Text + "IS NULL")]
        public void CaseSensitive(DatabaseType dialect, FilterOperator op, string where)
        {
            var sql = BuildQuery(dialect, Nodes(op, caseSensitive: true)).GetSql("f");

            Assert.Equal(where, Where(sql));
        }

        [Theory]
        [InlineData(FilterOperator.GreaterThan, ">")]
        [InlineData(FilterOperator.GreaterThanOrEqualTo, ">=")]
        [InlineData(FilterOperator.LessThan, "<")]
        [InlineData(FilterOperator.LessThanOrEqualTo, "<=")]
        public void PostgresCaseInsensitiveOrderingLowersBothSides(FilterOperator op, string symbol)
        {
            // Regression: the value used to be lowered while the column wasn't
            // ("Name > LOWER('M')"), so the comparison mixed cases; then neither side was, so
            // ordering was case-sensitive, unlike SQL Server's case-insensitive collation.
            var sql = BuildQuery(PG, Employees, Filter("f", "e", 1, op.ToString(), "M")).GetSql("f");

            Assert.Equal("LOWER(" + Text + ")" + symbol + " LOWER('M')", Where(sql));
        }

        [Theory]
        [InlineData(FilterOperator.GreaterThan, ">")]
        [InlineData(FilterOperator.GreaterThanOrEqualTo, ">=")]
        [InlineData(FilterOperator.LessThan, "<")]
        [InlineData(FilterOperator.LessThanOrEqualTo, "<=")]
        public void PostgresCaseSensitiveOrderingLowersNeitherSide(FilterOperator op, string symbol)
        {
            var sql = BuildQuery(PG, Employees, Filter("f", "e", 1, op.ToString(), "M", caseSensitive: true)).GetSql("f");

            Assert.Equal(Text + symbol + " 'M'", Where(sql));
            Assert.DoesNotContain("LOWER", sql);
        }

        // ------------------------------------------------------------------ value types

        [Theory]
        [InlineData(SS, "42", "node_e.Column_0 = 42")]
        [InlineData(PG, "42", "node_e.Column_0 = 42")]
        [InlineData(MY, "42", "node_e.Column_0 = 42")]
        [InlineData(SS, "-1.50", "node_e.Column_0 = -1.50")]
        [InlineData(PG, "1e3", "node_e.Column_0 = 1000")]
        [InlineData(MY, " 7 ", "node_e.Column_0 = 7")]
        [InlineData(SS, "abc", "node_e.Column_0 = N'abc'")]
        [InlineData(PG, "abc", "node_e.Column_0 = 'abc'")]
        [InlineData(MY, "abc", "node_e.Column_0 = 'abc'")]
        public void NumberColumn(DatabaseType dialect, string value, string where)
        {
            var sql = Sql(dialect, "f", Employees, Filter("f", "e", 0, "EqualTo", value));

            Assert.Equal(where, Where(sql));
        }

        [Fact]
        public void NumericJsonValueIsRenderedInvariantly()
        {
            var sql = Sql(MY, "f", Employees, Node("f", "Filter", "Inputs", new[] { "e" }, "FilterColumnIndex", 0, "Operator", "GreaterThan", "FilterValue1", 2.5));

            Assert.Equal("node_e.Column_0 > 2.5", Where(sql));
        }

        [Theory]
        [InlineData(SS, "yes", "node_e.Column_4 = 1")]
        [InlineData(SS, "FALSE", "node_e.Column_4 = 0")]
        [InlineData(SS, "maybe", "node_e.Column_4 = N'maybe'")]
        [InlineData(PG, "1", "node_e.Column_4 = TRUE")]
        [InlineData(PG, "no", "node_e.Column_4 = FALSE")]
        [InlineData(PG, "maybe", "node_e.Column_4 = FALSE")]
        [InlineData(MY, "True", "node_e.Column_4 = 1")]
        [InlineData(MY, "0", "node_e.Column_4 = 0")]
        [InlineData(MY, "maybe", "node_e.Column_4 = 'maybe'")]
        public void BoolColumn(DatabaseType dialect, string value, string where)
        {
            var sql = Sql(dialect, "f", Employees, Filter("f", "e", 4, "EqualTo", value));

            Assert.Equal(where, Where(sql));
        }

        [Theory]
        [InlineData(SS, "node_e.Column_3 > N'2024-01-31'")]
        [InlineData(PG, "node_e.Column_3 > '2024-01-31'")]
        [InlineData(MY, "node_e.Column_3 > '2024-01-31'")]
        public void DateColumnComparisonIsNotCollated(DatabaseType dialect, string where)
        {
            var sql = Sql(dialect, "f", Employees, Filter("f", "e", 3, "GreaterThan", "2024-01-31"));

            Assert.Equal(where, Where(sql));
        }

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void MissingValueIsAnEmptyString(DatabaseType dialect)
        {
            var command = BuildQuery(dialect, Employees, Node("f", "Filter", "Inputs", new[] { "e" }, "FilterColumnIndex", 1, "Operator", "EqualTo", "FilterValue1", null))
                .GetCommand("f");

            Assert.Equal("", Assert.Single(command.Parameters).Value);
        }

        // ------------------------------------------------------------------ compare with a column

        [Theory]
        [InlineData(SS, FilterOperator.EqualTo, Text + "COLLATE Latin1_General_CI_AS = node_e.Column_5")]
        [InlineData(PG, FilterOperator.EqualTo, "LOWER(" + Text + ")= LOWER(node_e.Column_5)")]
        [InlineData(MY, FilterOperator.EqualTo, Text + "= node_e.Column_5")]
        [InlineData(SS, FilterOperator.LessThan, Text + "COLLATE Latin1_General_CI_AS < node_e.Column_5")]
        [InlineData(PG, FilterOperator.LessThan, "LOWER(" + Text + ")< LOWER(node_e.Column_5)")]
        [InlineData(MY, FilterOperator.LessThan, Text + "< node_e.Column_5")]
        [InlineData(SS, FilterOperator.StartsWith, Text + "COLLATE Latin1_General_CI_AS LIKE CONCAT(node_e.Column_5,'%')")]
        [InlineData(PG, FilterOperator.StartsWith, Text + "ILIKE CONCAT(node_e.Column_5,'%')")]
        [InlineData(MY, FilterOperator.StartsWith, Text + "LIKE CONCAT(node_e.Column_5,'%')")]
        [InlineData(SS, FilterOperator.EndsWith, Text + "COLLATE Latin1_General_CI_AS LIKE CONCAT('%',node_e.Column_5)")]
        [InlineData(PG, FilterOperator.EndsWith, Text + "ILIKE CONCAT('%',node_e.Column_5)")]
        [InlineData(MY, FilterOperator.EndsWith, Text + "LIKE CONCAT('%',node_e.Column_5)")]
        [InlineData(SS, FilterOperator.Contains, Text + "COLLATE Latin1_General_CI_AS LIKE CONCAT('%',node_e.Column_5,'%')")]
        [InlineData(PG, FilterOperator.Contains, Text + "ILIKE CONCAT('%',node_e.Column_5,'%')")]
        [InlineData(MY, FilterOperator.Contains, Text + "LIKE CONCAT('%',node_e.Column_5,'%')")]
        [InlineData(SS, FilterOperator.DoesNotContain, Text + "COLLATE Latin1_General_CI_AS NOT LIKE CONCAT('%',node_e.Column_5,'%')")]
        [InlineData(PG, FilterOperator.DoesNotContain, Text + "NOT ILIKE CONCAT('%',node_e.Column_5,'%')")]
        [InlineData(MY, FilterOperator.DoesNotContain, Text + "NOT LIKE CONCAT('%',node_e.Column_5,'%')")]
        public void CompareColumn(DatabaseType dialect, FilterOperator op, string where)
        {
            var query = BuildQuery(dialect, Employees,
                Node("f", "Filter", "Inputs", new[] { "e" }, "FilterColumnIndex", 1, "Operator", op.ToString(), "FilterCompareColumnIndex", 5));

            var command = query.GetCommand("f");

            Assert.Equal(where, Where(command.Sql));
            Assert.Empty(command.Parameters);
        }

        [Fact]
        public void BlankCompareColumnFallsBackToTheValue()
        {
            var sql = Sql(MY, "f", Employees,
                Node("f", "Filter", "Inputs", new[] { "e" }, "FilterColumnIndex", 1, "Operator", "EqualTo", "FilterCompareColumnIndex", " ", "FilterValue1", "x"));

            Assert.Equal(Text + "= 'x'", Where(sql));
        }

        // ------------------------------------------------------------------ N days and inputs

        [Theory]
        [InlineData(SS, "LastNDays", "-3", "DATEDIFF(d, GETDATE(), " + Date + ") BETWEEN 3 AND -1")]
        [InlineData(PG, "NextNDays", "1", Date + "::date - NOW()::date BETWEEN 0 AND 0")]
        [InlineData(MY, "NextNDays", "-2", "DATEDIFF(" + Date + ", NOW()) BETWEEN 0 AND -3")]
        public void NDaysRendersSignedIntegers(DatabaseType dialect, string op, string days, string where)
        {
            var sql = Sql(dialect, "f", Employees, Filter("f", "e", 3, op, days));

            Assert.Equal(where, Where(sql));
            Assert.DoesNotContain("--", sql);
        }

        [Theory]
        [InlineData(SS, "LastNDays", "abc")]
        [InlineData(PG, "LastNDays", "1.5")]
        [InlineData(MY, "LastNDays", "")]
        [InlineData(SS, "NextNDays", "ten")]
        [InlineData(PG, "NextNDays", "99999999999")]
        [InlineData(MY, "NextNDays", null)]
        public void NDaysWithANonIntegerValueIsRefused(DatabaseType dialect, string op, string days)
        {
            // Used to give "WHERE " with nothing after it.
            var query = BuildQuery(dialect, Employees, Filter("f", "e", 3, op, days));

            var error = Assert.Throws<QueryDefinitionException>(() => query.GetSql("f"));
            Assert.Contains("whole number", error.Message);
            Assert.Throws<QueryDefinitionException>(() => query.GetCommand("f", 0, 10));
            Assert.Throws<QueryDefinitionException>(() => query.GetRowCountSql("f"));
            Assert.False(Node(query, "f").IsConfigured());
        }

        [Theory]
        [InlineData(" 5 ")]
        [InlineData("+5")]
        public void NDaysAcceptsAnIntegerWithSignOrSpaces(string days)
        {
            var query = BuildQuery(PG, Employees, Filter("f", "e", 3, "LastNDays", days));

            Assert.Equal(Date + "::date - NOW()::date BETWEEN -5 AND -1", Where(query.GetSql("f")));
            Assert.True(Node(query, "f").IsConfigured());
        }

        // ------------------------------------------------------------------ LIKE on non-text columns

        private const string Number = "node_e.Column_0 ";

        [Theory]
        [InlineData(SS, FilterOperator.StartsWith, Number + "LIKE N'4%'")]
        [InlineData(PG, FilterOperator.StartsWith, "CAST(node_e.Column_0 AS text) ILIKE '4%'")]
        [InlineData(MY, FilterOperator.StartsWith, Number + "LIKE '4%'")]
        [InlineData(SS, FilterOperator.EndsWith, Number + "LIKE N'%4'")]
        [InlineData(PG, FilterOperator.EndsWith, "CAST(node_e.Column_0 AS text) ILIKE '%4'")]
        [InlineData(MY, FilterOperator.EndsWith, Number + "LIKE '%4'")]
        [InlineData(SS, FilterOperator.Contains, Number + "LIKE N'%4%'")]
        [InlineData(PG, FilterOperator.Contains, "CAST(node_e.Column_0 AS text) ILIKE '%4%'")]
        [InlineData(MY, FilterOperator.Contains, Number + "LIKE '%4%'")]
        [InlineData(SS, FilterOperator.DoesNotContain, Number + "NOT LIKE N'%4%'")]
        [InlineData(PG, FilterOperator.DoesNotContain, "CAST(node_e.Column_0 AS text) NOT ILIKE '%4%'")]
        [InlineData(MY, FilterOperator.DoesNotContain, Number + "NOT LIKE '%4%'")]
        public void LikeOnANumberColumn(DatabaseType dialect, FilterOperator op, string where)
        {
            // PostgreSQL has no LIKE for numbers ("operator does not exist: integer ~~* unknown"):
            // the column is cast to text. SQL Server and MySQL convert implicitly.
            var query = BuildQuery(dialect, Employees, Filter("f", "e", 0, op.ToString(), "4"));

            Assert.Equal(where, Where(query.GetSql("f")));

            var command = query.GetCommand("f");
            Assert.Equal(where.Replace(SqlDialect.StringLiteral(dialect, Assert.Single(command.Parameters).Value), "@qtp0"), Where(command.Sql));
        }

        [Theory]
        [InlineData(FilterOperator.StartsWith, "CAST(node_e.Column_0 AS text) LIKE '4%'")]
        [InlineData(FilterOperator.DoesNotContain, "CAST(node_e.Column_0 AS text) NOT LIKE '%4%'")]
        public void PostgresCaseSensitiveLikeOnANumberColumn(FilterOperator op, string where)
        {
            var sql = Sql(PG, "f", Employees, Filter("f", "e", 0, op.ToString(), "4", caseSensitive: true));

            Assert.Equal(where, Where(sql));
        }

        [Theory]
        [InlineData(3, "CAST(node_e.Column_3 AS text) ILIKE '%2024%'")]   // datetime
        [InlineData(4, "CAST(node_e.Column_4 AS text) ILIKE '%2024%'")]   // bit
        [InlineData(5, "CAST(node_e.Column_5 AS text) ILIKE '%2024%'")]   // xml
        [InlineData(1, Text + "ILIKE '%2024%'")]                          // varchar: no cast
        public void PostgresLikeCastsEveryNonTextColumn(int column, string where)
        {
            var sql = Sql(PG, "f", Employees, Filter("f", "e", column, "Contains", "2024"));

            Assert.Equal(where, Where(sql));
        }

        [Fact]
        public void PostgresLikeOnANumberColumnAgainstAnotherColumn()
        {
            var sql = Sql(PG, "f", Employees,
                Node("f", "Filter", "Inputs", new[] { "e" }, "FilterColumnIndex", 0, "Operator", "Contains", "FilterCompareColumnIndex", 2));

            Assert.Equal("CAST(node_e.Column_0 AS text) ILIKE CONCAT('%',node_e.Column_2,'%')", Where(sql));
        }

        [Theory]
        [InlineData(FilterOperator.EqualTo, Number + "= 4")]
        [InlineData(FilterOperator.GreaterThan, Number + "> 4")]
        [InlineData(FilterOperator.IsEmpty, Number + "IS NULL")]
        public void PostgresNonLikeOperatorsOnANumberColumnAreNotCast(FilterOperator op, string where)
        {
            var sql = Sql(PG, "f", Employees, Filter("f", "e", 0, op.ToString(), "4"));

            Assert.Equal(where, Where(sql));
        }

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void FilterWithoutInputsSelectsNull(DatabaseType dialect)
        {
            var query = BuildQuery(dialect, Node("f", "Filter", "Inputs", new string[0], "FilterColumnIndex", 0, "Operator", "EqualTo", "FilterValue1", "x"));
            var filter = (FilterNode)Node(query, "f");

            Assert.Equal("SELECT NULL", filter.GetQuerySql());
            Assert.False(filter.IsConfigured());
        }

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void FilterOverAnotherFilterReferencesItsAlias(DatabaseType dialect)
        {
            var sql = Sql(dialect, "g", Employees, Filter("f", "e", 0, "GreaterThan", "1"), Filter("g", "f", 1, "IsNotEmpty", ""));

            Assert.Contains("node_e WHERE node_e.Column_0 > 1", sql);
            Assert.Contains(dialect == MY ? ") AS node_f WHERE node_f.Column_1 " : "SELECT * FROM node_f WHERE node_f.Column_1 ", sql);
        }

        [Fact]
        public void IsConfigured()
        {
            var query = BuildQuery(MY, Employees,
                Filter("withValue", "e", 1, "EqualTo", "x"),
                Node("withColumn", "Filter", "Inputs", new[] { "e" }, "FilterColumnIndex", 1, "Operator", "EqualTo", "FilterCompareColumnIndex", 2),
                Node("noValue", "Filter", "Inputs", new[] { "e" }, "FilterColumnIndex", 1, "Operator", "EqualTo"),
                Node("noColumn", "Filter", "Inputs", new[] { "e" }, "Operator", "EqualTo", "FilterValue1", "x"));

            Assert.True(Node(query, "withValue").IsConfigured());
            Assert.True(Node(query, "withColumn").IsConfigured());
            Assert.False(Node(query, "noValue").IsConfigured());
            Assert.False(Node(query, "noColumn").IsConfigured());
        }

        [Fact]
        public void SettingsAreRead()
        {
            var query = BuildQuery(MY, Employees,
                Node("f", "Filter", "Inputs", new[] { "e" }, "FilterColumnIndex", "2", "Operator", "Contains", "FilterCompareColumnIndex", "1", "FilterValue1", 12, "CaseSensitive", true));
            var filter = (FilterNode)Node(query, "f");

            Assert.Equal(2, filter.FilterColumnIndex);
            Assert.Equal(FilterOperator.Contains, filter.Operator);
            Assert.Equal(1, filter.FilterCompareColumnIndex);
            Assert.Equal("12", filter.FilterValue1);
            Assert.True(filter.CaseSensitive);
            Assert.Equal(new[] { "ID", "Name", "DeptID", "Hired", "Active", "Notes" }, filter.GetColumns());
            Assert.Equal(new[] { "int", "varchar", "int", "datetime", "bit", "xml" }, filter.GetColumnTypes());
        }
    }
}
