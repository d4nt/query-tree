using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;
using static QueryTree.Engine.Tests.EngineTestSupport;

namespace QueryTree.Engine.Tests
{
    /// <summary>
    /// SQL generated for <see cref="DatabaseType.Snowflake"/>: every node type (Data Table, Join,
    /// Filter, Sort, Select, Summarize, Extract, Append), identifier quoting and alias case,
    /// paging and bind parameters. Snowflake builds one CTE per node, like SQL Server and
    /// PostgreSQL, and pages with LIMIT/OFFSET.
    ///
    /// Alias case: the Engine's own names (<c>node_x</c>, <c>table_x</c>, <c>Column_n</c>) are
    /// always written unquoted, so Snowflake folds every definition and every reference to
    /// UPPER alike; schema names are always quoted, exactly as introspection reported them
    /// (Snowflake reports unquoted-created names in UPPER case).
    /// </summary>
    public class SnowflakeSqlTests
    {
        private const DatabaseType SF = DatabaseType.Snowflake;

        /// <summary>
        /// A schema as Snowflake's INFORMATION_SCHEMA reports it (upper-case names, Snowflake types).
        /// EMPLOYEES: ID NUMBER (0), NAME TEXT (1), DEPT_ID NUMBER (2), HIRED TIMESTAMP_NTZ (3),
        /// ACTIVE BOOLEAN (4), PROFILE VARIANT (5). DEPARTMENTS: ID NUMBER (0), NAME TEXT (1).
        /// </summary>
        private static List<ITableInfo> Tables => new List<ITableInfo>
        {
            new MockTableInfo
            {
                DisplayName = "EMPLOYEES",
                Columns = new List<IColumnInfo>
                {
                    new MockColumnInfo { Name = "ID", DataType = "NUMBER" },
                    new MockColumnInfo { Name = "NAME", DataType = "TEXT" },
                    new MockColumnInfo { Name = "DEPT_ID", DataType = "NUMBER" },
                    new MockColumnInfo { Name = "HIRED", DataType = "TIMESTAMP_NTZ" },
                    new MockColumnInfo { Name = "ACTIVE", DataType = "BOOLEAN" },
                    new MockColumnInfo { Name = "PROFILE", DataType = "VARIANT" },
                }
            },
            new MockTableInfo
            {
                DisplayName = "DEPARTMENTS",
                Columns = new List<IColumnInfo>
                {
                    new MockColumnInfo { Name = "ID", DataType = "NUMBER" },
                    new MockColumnInfo { Name = "NAME", DataType = "TEXT" },
                }
            },
            new MockTableInfo
            {
                DisplayName = "SALES.ORDERS",
                Columns = new List<IColumnInfo>
                {
                    new MockColumnInfo { Name = "ID", DataType = "NUMBER" },
                    new MockColumnInfo { Name = "TOTAL", DataType = "NUMBER" },
                }
            },
            new MockTableInfo
            {
                // created with quoted, mixed-case names: they must stay quoted, case and all
                DisplayName = "Mixed.camelTable",
                Columns = new List<IColumnInfo> { new MockColumnInfo { Name = "camelCol", DataType = "VARCHAR" } }
            },
            new MockTableInfo
            {
                DisplayName = "odd\"table",
                Columns = new List<IColumnInfo>
                {
                    new MockColumnInfo { Name = "a\" FROM x; --", DataType = "TEXT" },
                    new MockColumnInfo { Name = "COLUMN_0", DataType = "NUMBER" },
                }
            },
        };

        private static Query Build(params object[] nodes) => new Query(SF, Json(nodes), Tables);

        private static string Sql(string target, params object[] nodes) => Build(nodes).GetSql(target);

        private static EngineCommand Command(string target, params object[] nodes) => Build(nodes).GetCommand(target);

        private static Dictionary<string, object> Emp => Table("e", "EMPLOYEES");
        private static Dictionary<string, object> Dept => Table("d", "DEPARTMENTS");

        private static string Q(string name) => "\"" + name + "\"";

        private const string EmpColumns =
            "table_e.\"ID\" AS Column_0,table_e.\"NAME\" AS Column_1,table_e.\"DEPT_ID\" AS Column_2," +
            "table_e.\"HIRED\" AS Column_3,table_e.\"ACTIVE\" AS Column_4,TO_VARCHAR(table_e.\"PROFILE\") AS Column_5";

        private const string EmpBody = "SELECT " + EmpColumns + " FROM \"EMPLOYEES\" AS table_e";

        private const string DeptBody = "SELECT table_d.\"ID\" AS Column_0,table_d.\"NAME\" AS Column_1 FROM \"DEPARTMENTS\" AS table_d";

        private static string Output(params string[] names) =>
            string.Join(",", names.Select((n, i) => $"Column_{i} AS {Q(n)}"));

        private static readonly string[] EmpNames = { "ID", "NAME", "DEPT_ID", "HIRED", "ACTIVE", "PROFILE" };

        // ------------------------------------------------------------------ enum

        [Fact]
        public void EnumValuesOfSavedConnectionsAreUnchanged()
        {
            Assert.Equal(0, (int)DatabaseType.MySQL);
            Assert.Equal(1, (int)DatabaseType.SQLServer);
            Assert.Equal(3, (int)DatabaseType.PostgreSQL);
            Assert.Equal(4, (int)DatabaseType.Snowflake);
            Assert.Equal(DatabaseType.Snowflake, Enum.Parse<DatabaseType>("4"));
            Assert.Equal(DatabaseType.Snowflake, Enum.Parse<DatabaseType>("Snowflake"));
        }

        // ------------------------------------------------------------------ quoting

        [Theory]
        [InlineData("ORDERS", "\"ORDERS\"")]
        [InlineData("camelCase", "\"camelCase\"")]          // quoted identifiers keep their case
        [InlineData("a\"b", "\"a\"\"b\"")]                   // closing quote doubled
        [InlineData("x\" FROM y; --", "\"x\"\" FROM y; --\"")]
        [InlineData("", "\"\"")]
        [InlineData(null, "\"\"")]
        public void QuoteIdentifier(string name, string expected)
        {
            Assert.Equal(expected, SqlDialect.QuoteIdentifier(SF, name));
        }

        [Theory]
        [InlineData("ORDERS", "\"ORDERS\"")]
        [InlineData("SALES.ORDERS", "\"SALES\".\"ORDERS\"")]
        [InlineData("DB.SALES.ORDERS", "\"DB\".\"SALES\".\"ORDERS\"")]
        [InlineData("odd\"schema.t", "\"odd\"\"schema\".\"t\"")]
        public void QuoteTableName(string table, string expected)
        {
            Assert.Equal(expected, SqlDialect.QuoteTableName(SF, table));
        }

        [Theory]
        [InlineData("Sm", "'Sm'")]
        [InlineData("O'Brien", "'O''Brien'")]
        [InlineData("a\\", "'a\\\\'")]                       // backslash is an escape in Snowflake strings
        [InlineData("\\' OR 1=1 -- ", "'\\\\'' OR 1=1 -- '")]
        [InlineData(null, "NULL")]
        public void DisplayedStringLiteral(string value, string expected)
        {
            Assert.Equal(expected, SqlDialect.StringLiteral(SF, value));
        }

        [Fact]
        public void HostileTableAndColumnNamesAreQuotedWithTheClosingQuoteEscaped()
        {
            var sql = Sql("h", Table("h", "odd\"table"));

            Assert.Equal(
                "WITH node_h AS (SELECT table_h.\"a\"\" FROM x; --\" AS Column_0,table_h.\"COLUMN_0\" AS Column_1 FROM \"odd\"\"table\" AS table_h)" +
                "SELECT Column_0 AS \"a\"\" FROM x; --\",Column_1 AS \"COLUMN_0\" FROM node_h ORDER BY node_h.Column_0 ASC",
                sql);
        }

        [Fact]
        public void HostileSelectAliasIsQuoted()
        {
            var sql = Sql("s", Emp, Node("s", "Select", "Inputs", new[] { "e" },
                "IncludedColumnIndexes", new[] { 1 }, "ColumnAliases", new[] { "x\" FROM y; --" }));

            Assert.EndsWith("SELECT Column_0 AS \"x\"\" FROM y; --\" FROM node_s ORDER BY node_s.Column_0 ASC", sql);
        }

        [Fact]
        public void MixedCaseNamesStayQuotedAsReported()
        {
            var sql = Sql("m", Table("m", "Mixed.camelTable"));

            Assert.Equal(
                "WITH node_m AS (SELECT table_m.\"camelCol\" AS Column_0 FROM \"Mixed\".\"camelTable\" AS table_m)" +
                "SELECT Column_0 AS \"camelCol\" FROM node_m ORDER BY node_m.Column_0 ASC",
                sql);
        }

        [Fact]
        public void AnOutputColumnNamedLikeAnEngineAliasCantCaptureTheSort()
        {
            // Unquoted Column_0 folds to COLUMN_0, the name of this table's second column (an
            // output alias). The ORDER BY is qualified with the node alias, so it still means
            // the node's first column.
            var sql = Sql("h", Table("h", "odd\"table"));

            Assert.Contains("Column_1 AS \"COLUMN_0\" FROM node_h ORDER BY node_h.Column_0 ASC", sql);
        }

        /// <summary>
        /// Every Engine alias is unquoted (so it folds to UPPER both where it is defined and where
        /// it is used), and every node / table alias used is defined.
        /// </summary>
        [Fact]
        public void EngineAliasesAreUnquotedAndEveryReferenceIsDefined()
        {
            var nodes = new object[]
            {
                Emp, Dept, Table("Ab-1", "SALES.ORDERS"),
                Join("j", "e", "d", "Inner", leftColumn: "DEPT_ID"),
                Filter("f", "j", 1, "Contains", "a"),
                Node("s", "Sort", "Inputs", new[] { "f" }, "SortColumns", new[] { "NAME" }, "SortDirections", new[] { false }),
                Node("x", "Extract", "Inputs", new[] { "s" }, "InputColumnIndex", 1, "StartType", "2", "StartPosition", 2,
                    "EndType", "1", "ResultColumnName", "Part"),
                Node("m", "Summarize", "Inputs", new[] { "x" }, "GroupByColumnIndexes", new[] { 3 }, "GroupByFunctions", new[] { "2" },
                    "AggColumnIndexes", new[] { 0 }, "AggFunctions", new[] { "6" }),
                Node("a", "Append", "Inputs", new[] { "Ab-1", "d" }, "IncludeUniqueColumns", true),
            };

            foreach (var target in new[] { "m", "a" })
            {
                var query = Build(nodes);
                foreach (var sql in new[] { query.GetSql(target), query.GetSql(target, 0, 10), query.GetRowCountSql(target) })
                {
                    Assert.DoesNotMatch("\"(node|table)_", sql);
                    Assert.DoesNotMatch("\"Column_", sql);

                    var defined = new HashSet<string>(
                        Regex.Matches(sql, @"\b(node_\w+) AS \(|AS (node_\w+|table_\w+)\b")
                            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value),
                        StringComparer.OrdinalIgnoreCase);
                    foreach (Match used in Regex.Matches(sql, @"\b(node|table)_\w+(?=\.)"))
                    {
                        Assert.Contains(used.Value, defined);
                    }
                }
            }

            // The "-" of an id becomes "_" in its aliases, everywhere.
            var append = Build(nodes).GetSql("a");
            Assert.Contains("node_Ab_1 AS (SELECT table_Ab_1.\"ID\" AS Column_0,table_Ab_1.\"TOTAL\" AS Column_1 FROM \"SALES\".\"ORDERS\" AS table_Ab_1)", append);
            Assert.Contains("SELECT node_Ab_1.Column_0 AS Column_0,node_Ab_1.Column_1 AS Column_1,NULL AS Column_2 FROM node_Ab_1 UNION ALL SELECT node_d.Column_0 AS Column_3,NULL AS Column_4,node_d.Column_1 AS Column_5 FROM node_d", append);
        }

        [Fact]
        public void NodeIdsThatOnlyDifferInCaseAreRefused()
        {
            // Unquoted node_a and node_A would both be NODE_A in Snowflake.
            Assert.Throws<QueryDefinitionException>(() => Build(Table("a", "EMPLOYEES"), Table("A", "DEPARTMENTS")));
        }

        // ------------------------------------------------------------------ Data Table

        [Fact]
        public void DataTable()
        {
            Assert.Equal(
                $"WITH node_d AS ({DeptBody})SELECT {Output("ID", "NAME")} FROM node_d ORDER BY node_d.Column_0 ASC",
                Sql("d", Dept));
        }

        [Fact]
        public void DataTablePageUsesLimitOffset()
        {
            var query = Build(Dept);

            Assert.Equal(
                $"WITH node_d AS ({DeptBody})SELECT {Output("ID", "NAME")} FROM node_d ORDER BY node_d.Column_0 ASC,node_d.Column_1 ASC LIMIT 10 OFFSET 20",
                query.GetSql("d", 20, 10));
            Assert.Equal(
                $"WITH node_d AS ({DeptBody})SELECT {Output("ID", "NAME")} FROM node_d ORDER BY node_d.Column_0 ASC,node_d.Column_1 ASC LIMIT 1 OFFSET 0",
                query.GetCommand("d", 0, 1).Sql);
            Assert.DoesNotContain("ROW_NUMBER", query.GetSql("d", 20, 10));
        }

        [Fact]
        public void DataTableRowCount()
        {
            var query = Build(Dept);
            var expected = $"WITH node_d AS ({DeptBody})SELECT COUNT(*) FROM ({DeptBody}) as node_d";

            Assert.Equal(expected, query.GetRowCountSql("d"));
            var command = query.GetRowCountCommand("d");
            Assert.Equal(expected, command.Sql);
            Assert.Empty(command.Parameters);
        }

        [Fact]
        public void DataTableWithSchemaAndSemiStructuredColumn()
        {
            Assert.Contains("FROM \"SALES\".\"ORDERS\" AS table_o", Sql("o", Table("o", "SALES.ORDERS")));

            var sql = Sql("e", Emp);
            Assert.Equal($"WITH node_e AS ({EmpBody})SELECT {Output(EmpNames)} FROM node_e ORDER BY node_e.Column_0 ASC", sql);
        }

        [Fact]
        public void DataTableOnAMissingTableIsRefused()
        {
            Assert.Throws<QueryDefinitionException>(() => Sql("t", Table("t", "NOPE")));
        }

        // ------------------------------------------------------------------ Join

        private const string DeptAfterEmp = "table_d.\"ID\" AS Column_6,table_d.\"NAME\" AS Column_7";

        [Theory]
        [InlineData("Inner", "INNER JOIN")]
        [InlineData("LeftOuter", "LEFT OUTER JOIN")]
        [InlineData("RightOuter", "RIGHT OUTER JOIN")]
        [InlineData("FullOuter", "FULL OUTER JOIN")]   // native, not MySQL's UNION ALL emulation
        public void JoinOfTwoTables(string joinType, string keyword)
        {
            var sql = Sql("j", Emp, Dept, Join("j", "e", "d", joinType, leftColumn: "DEPT_ID"));

            // The tables' own CTEs are defined too (unused: the join reads the tables directly).
            Assert.Equal(
                $"WITH node_d AS ({DeptBody}),node_e AS ({EmpBody}),node_j AS (SELECT {EmpColumns},{DeptAfterEmp} FROM \"EMPLOYEES\" AS table_e " +
                $"{keyword} \"DEPARTMENTS\" AS table_d ON table_e.\"DEPT_ID\" = table_d.\"ID\")" +
                $"SELECT {Output(EmpNames.Concat(new[] { "ID", "NAME" }).ToArray())} FROM node_j ORDER BY node_j.Column_0 ASC",
                sql);
            Assert.DoesNotContain("UNION", sql);
        }

        [Fact]
        public void CrossJoin()
        {
            var sql = Sql("j", Emp, Dept, Join("j", "e", "d", "Cross", leftColumn: "DEPT_ID"));

            Assert.Contains($"node_j AS (SELECT {EmpColumns},{DeptAfterEmp} FROM \"EMPLOYEES\" AS table_e CROSS JOIN \"DEPARTMENTS\" AS table_d)", sql);
            Assert.DoesNotContain(" ON ", sql);
        }

        [Fact]
        public void CrossJoinWithoutColumns()
        {
            var sql = Sql("j", Emp, Dept, Join("j", "e", "d", "Cross", leftColumn: "", rightColumn: ""));

            Assert.Contains($"node_j AS (SELECT {EmpColumns},{DeptAfterEmp} FROM \"EMPLOYEES\" AS table_e CROSS JOIN \"DEPARTMENTS\" AS table_d)", sql);
            Assert.DoesNotContain(" ON ", sql);
        }

        [Fact]
        public void JoinOfNonTableInputsUsesTheirCtes()
        {
            var sql = Sql("j", Emp, Dept,
                Node("s", "Sort", "Inputs", new[] { "e" }, "SortColumns", new[] { "NAME" }, "SortDirections", new[] { true }),
                Filter("f", "d", 0, "GreaterThan", "1"),
                Join("j", "s", "f", "LeftOuter", leftColumn: "DEPT_ID"));

            Assert.Contains(
                "node_j AS (SELECT node_s.Column_0 AS Column_0,node_s.Column_1 AS Column_1,node_s.Column_2 AS Column_2,node_s.Column_3 AS Column_3," +
                "node_s.Column_4 AS Column_4,node_s.Column_5 AS Column_5,node_f.Column_0 AS Column_6,node_f.Column_1 AS Column_7" +
                " FROM node_s LEFT OUTER JOIN node_f ON node_s.Column_2 = node_f.Column_0)", sql);
            Assert.Contains($"node_s AS (SELECT * FROM node_e)", sql);
            Assert.Contains($"node_f AS (SELECT * FROM node_d WHERE node_d.Column_0 > 1)", sql);
            // The sort carries to the join's output.
            Assert.EndsWith("FROM node_j ORDER BY node_j.Column_1 ASC", sql);
        }

        // ------------------------------------------------------------------ Filter

        private const string Text = "node_e.Column_1 ";
        private const string Date = "node_e.Column_3 ";
        private const string Days = "DATEDIFF(day, CURRENT_DATE(), CAST(node_e.Column_3 AS DATE))";
        private const string Month = "(MONTH(node_e.Column_3 ) + 12 * YEAR(node_e.Column_3 )) - (MONTH(CURRENT_TIMESTAMP()) + 12 * YEAR(CURRENT_TIMESTAMP()))";

        /// <summary>(operator, column, value, WHERE condition as run, bound value or null).</summary>
        public static IEnumerable<object[]> FilterCases() => new[]
        {
            // Snowflake compares text case-sensitively: a case-insensitive filter lowers both sides / uses ILIKE.
            new object[] { "EqualTo", 1, "Sm", "LOWER(" + Text + ")= LOWER(:1)", "Sm" },
            new object[] { "DoesNotEqual", 1, "Sm", "LOWER(" + Text + ")<> LOWER(:1)", "Sm" },
            new object[] { "GreaterThan", 1, "Sm", "LOWER(" + Text + ")> LOWER(:1)", "Sm" },
            new object[] { "GreaterThanOrEqualTo", 1, "Sm", "LOWER(" + Text + ")>= LOWER(:1)", "Sm" },
            new object[] { "LessThan", 1, "Sm", "LOWER(" + Text + ")< LOWER(:1)", "Sm" },
            new object[] { "LessThanOrEqualTo", 1, "Sm", "LOWER(" + Text + ")<= LOWER(:1)", "Sm" },
            new object[] { "StartsWith", 1, "Sm", Text + "ILIKE :1", "Sm%" },
            new object[] { "EndsWith", 1, "Sm", Text + "ILIKE :1", "%Sm" },
            new object[] { "Contains", 1, "Sm", Text + "ILIKE :1", "%Sm%" },
            new object[] { "DoesNotContain", 1, "Sm", Text + "NOT ILIKE :1", "%Sm%" },
            new object[] { "IsEmpty", 1, "", Text + "IS NULL", null },
            new object[] { "IsNotEmpty", 1, "", Text + "IS NOT NULL", null },
            // numbers and booleans are parsed and re-rendered, never bound
            new object[] { "GreaterThan", 0, "42.50", "node_e.Column_0 > 42.50", null },
            new object[] { "EqualTo", 4, "yes", "node_e.Column_4 = TRUE", null },
            new object[] { "EqualTo", 4, "0", "node_e.Column_4 = FALSE", null },
            // a number that doesn't parse is bound
            new object[] { "EqualTo", 0, "1; DROP", "node_e.Column_0 = :1", "1; DROP" },
            // LIKE on a non-text column casts it to text first
            new object[] { "Contains", 0, "4", "CAST(node_e.Column_0 AS VARCHAR) ILIKE :1", "%4%" },
            new object[] { "StartsWith", 3, "2024", "CAST(node_e.Column_3 AS VARCHAR) ILIKE :1", "2024%" },
            // dates compare with a bound value (Snowflake casts the text)
            new object[] { "GreaterThan", 3, "2024-01-01", Date + "> :1", "2024-01-01" },
            // relative dates
            new object[] { "Last24Hours", 3, "", Date + " BETWEEN DATEADD(hour, -24, CURRENT_TIMESTAMP()) AND CURRENT_TIMESTAMP()", null },
            new object[] { "Next24Hours", 3, "", Date + " BETWEEN CURRENT_TIMESTAMP() AND DATEADD(hour, 24, CURRENT_TIMESTAMP())", null },
            new object[] { "Last7Days", 3, "", Days + " BETWEEN -7 AND -1", null },
            new object[] { "Next7Days", 3, "", Days + " BETWEEN 0 AND 6", null },
            new object[] { "Last90Days", 3, "", Days + " BETWEEN -90 AND -1", null },
            new object[] { "Next90Days", 3, "", Days + " BETWEEN 0 AND 89", null },
            new object[] { "LastNDays", 3, "10", Days + " BETWEEN -10 AND -1", null },
            new object[] { "NextNDays", 3, "10", Days + " BETWEEN 0 AND 9", null },
            new object[] { "LastNDays", 3, "-5", Days + " BETWEEN 5 AND -1", null },
            new object[] { "ThisMonth", 3, "", Month + " = 0", null },
            new object[] { "NextMonth", 3, "", Month + " = 1", null },
            new object[] { "LastMonth", 3, "", Month + " = -1", null },
        };

        [Theory]
        [MemberData(nameof(FilterCases))]
        public void FilterCondition(string op, int column, string value, string where, string bound)
        {
            var nodes = new object[] { Emp, EngineTestSupport.Filter("f", "e", column, op, value) };
            var command = Command("f", nodes);

            Assert.Equal(
                $"WITH node_e AS ({EmpBody}),node_f AS (SELECT * FROM node_e WHERE {where})" +
                $"SELECT {Output(EmpNames)} FROM node_f ORDER BY node_f.Column_0 ASC",
                command.Sql);

            if (bound == null)
            {
                Assert.Empty(command.Parameters);
            }
            else
            {
                var parameter = Assert.Single(command.Parameters);
                Assert.Equal(":1", parameter.Key);
                Assert.Equal(bound, parameter.Value);
            }
        }

        [Theory]
        [InlineData("EqualTo", Text + "= :1")]
        [InlineData("GreaterThan", Text + "> :1")]
        [InlineData("StartsWith", Text + "LIKE :1")]
        [InlineData("Contains", Text + "LIKE :1")]
        [InlineData("DoesNotContain", Text + "NOT LIKE :1")]
        [InlineData("EndsWith", Text + "LIKE :1")]
        public void CaseSensitiveFilterComparesAsIs(string op, string where)
        {
            var command = Command("f", Emp, EngineTestSupport.Filter("f", "e", 1, op, "Sm", caseSensitive: true));

            Assert.Contains("node_f AS (SELECT * FROM node_e WHERE " + where + ")", command.Sql);
            Assert.DoesNotContain("BINARY", command.Sql);
            Assert.DoesNotContain("COLLATE", command.Sql);
        }

        [Theory]
        [InlineData("EqualTo", "LOWER(" + Text + ")= LOWER(node_e.Column_5)")]
        [InlineData("StartsWith", Text + "ILIKE CONCAT(node_e.Column_5,'%')")]
        [InlineData("Contains", Text + "ILIKE CONCAT('%',node_e.Column_5,'%')")]
        [InlineData("EndsWith", Text + "ILIKE CONCAT('%',node_e.Column_5)")]
        public void FilterAgainstAnotherColumn(string op, string where)
        {
            var filter = Node("f", "Filter", "Inputs", new[] { "e" }, "FilterColumnIndex", 1, "Operator", op,
                "FilterCompareColumnIndex", 5, "CaseSensitive", false);
            var command = Command("f", Emp, filter);

            Assert.Contains("node_f AS (SELECT * FROM node_e WHERE " + where + ")", command.Sql);
            Assert.Empty(command.Parameters);
        }

        [Fact]
        public void FilterWithANonNumericDayCountIsRefused()
        {
            Assert.Throws<QueryDefinitionException>(() => Sql("f", Emp, EngineTestSupport.Filter("f", "e", 3, "LastNDays", "ten")));
        }

        [Fact]
        public void DisplayedFilterSqlWritesTheValueAsAnEscapedLiteral()
        {
            var sql = Sql("f", Emp, EngineTestSupport.Filter("f", "e", 1, "EqualTo", "O'Br\\ien"));

            Assert.Contains("WHERE LOWER(" + Text + ")= LOWER('O''Br\\\\ien'))", sql);
        }

        // ------------------------------------------------------------------ Sort

        [Fact]
        public void SortOrdersTheFetchQuery()
        {
            var query = Build(Emp,
                Node("s", "Sort", "Inputs", new[] { "e" }, "SortColumns", new[] { "NAME", "ID" }, "SortDirections", new[] { false, true }));

            var head = $"WITH node_e AS ({EmpBody}),node_s AS (SELECT * FROM node_e)SELECT {Output(EmpNames)} FROM node_s " +
                       "ORDER BY node_s.Column_1 DESC,node_s.Column_0 ASC";
            Assert.Equal(head, query.GetSql("s"));
            Assert.Equal(head + string.Concat(Enumerable.Range(2, EmpNames.Length - 2).Select(i => $",node_s.Column_{i} ASC")) + " LIMIT 50 OFFSET 100", query.GetSql("s", 100, 50));
        }

        [Fact]
        public void SortCarriesThroughFilterAndSelect()
        {
            var sql = Sql("p", Emp,
                Node("s", "Sort", "Inputs", new[] { "e" }, "SortColumns", new[] { "HIRED" }, "SortDirections", new[] { false }),
                EngineTestSupport.Filter("f", "s", 1, "IsNotEmpty", ""),
                Node("p", "Select", "Inputs", new[] { "f" }, "IncludedColumnIndexes", new[] { 1, 3 }));

            Assert.EndsWith($"SELECT {Output("NAME", "HIRED")} FROM node_p ORDER BY node_p.Column_1 DESC", sql);
        }

        [Fact]
        public void SortCarriesThroughASelectWithoutTheSortColumn()
        {
            var query = Build(Emp,
                Node("s", "Sort", "Inputs", new[] { "e" }, "SortColumns", new[] { "HIRED" }, "SortDirections", new[] { false }),
                Node("p", "Select", "Inputs", new[] { "s" }, "IncludedColumnIndexes", new[] { 1 }));

            var expected = "node_p AS (SELECT node_s.Column_1 AS Column_0,node_s.Column_3 AS SortKey_0 FROM node_s )" +
                           $"SELECT {Output("NAME")} FROM node_p ORDER BY node_p.SortKey_0 DESC";
            Assert.EndsWith(expected, query.GetSql("p"));
            Assert.EndsWith(expected + ",node_p.Column_0 ASC LIMIT 50 OFFSET 100", query.GetSql("p", 100, 50));
        }

        // ------------------------------------------------------------------ Select

        [Fact]
        public void SelectFromATableCollapsesIntoOneQuery()
        {
            var sql = Sql("s", Emp, Node("s", "Select", "Inputs", new[] { "e" },
                "IncludedColumnIndexes", new[] { 1, 0, 99 }, "ColumnAliases", new[] { "Full Name" }));

            Assert.Equal(
                $"WITH node_e AS ({EmpBody})," +
                "node_s AS (SELECT table_e.\"NAME\" AS Column_0,table_e.\"ID\" AS Column_1 FROM \"EMPLOYEES\" AS table_e )" +
                $"SELECT {Output("Full Name", "ID")} FROM node_s ORDER BY node_s.Column_0 ASC",
                sql);
        }

        [Fact]
        public void SelectFromAJoinUsesTheTableColumns()
        {
            var sql = Sql("s", Emp, Dept, Join("j", "e", "d", "Inner", leftColumn: "DEPT_ID"),
                Node("s", "Select", "Inputs", new[] { "j" }, "IncludedColumnIndexes", new[] { 1, 7 }, "ColumnAliases", new[] { null, "Department" }));

            Assert.Contains("node_s AS (SELECT table_e.\"NAME\" AS Column_0,table_d.\"NAME\" AS Column_1 FROM \"EMPLOYEES\" AS table_e " +
                            "INNER JOIN \"DEPARTMENTS\" AS table_d ON table_e.\"DEPT_ID\" = table_d.\"ID\")", sql);
            Assert.EndsWith($"SELECT {Output("NAME", "Department")} FROM node_s ORDER BY node_s.Column_0 ASC", sql);
        }

        [Fact]
        public void SelectFromAFilterReadsItsCte()
        {
            var sql = Sql("s", Emp, EngineTestSupport.Filter("f", "e", 1, "IsEmpty", ""),
                Node("s", "Select", "Inputs", new[] { "f" }, "IncludedColumnIndexes", new[] { 3 }));

            Assert.Contains("node_s AS (SELECT node_f.Column_3 AS Column_0 FROM node_f )", sql);
        }

        // ------------------------------------------------------------------ Summarize

        [Fact]
        public void SummarizeByMonthAndYearWithEveryAggregate()
        {
            var sql = Sql("m", Emp, Node("m", "Summarize", "Inputs", new[] { "e" },
                "GroupByColumnIndexes", new[] { 3, 3, 1 }, "GroupByFunctions", new[] { "2", "3", null },
                "AggColumnIndexes", new[] { 0, 2, 2, 2, 2, 2 }, "AggFunctions", new[] { "1", "2", "3", "4", "5", "6" }));

            const string groupBy = "Month(Column_3),Year(Column_3),Column_1";
            Assert.Equal(
                $"WITH node_e AS ({EmpBody}),node_m AS (SELECT Month(Column_3) AS Column_0,Year(Column_3) AS Column_1,Column_1 AS Column_2," +
                "COUNT(*) AS Column_3,SUM(Column_2) AS Column_4,MIN(Column_2) AS Column_5,MAX(Column_2) AS Column_6,AVG(Column_2) AS Column_7," +
                $"MEDIAN(CAST(Column_2 AS FLOAT)) AS Column_8 FROM node_e GROUP BY {groupBy})" +
                $"SELECT {Output("HIRED Month", "HIRED Year", "NAME", "Count", "Total DEPT_ID", "Minimum DEPT_ID", "Maximum DEPT_ID", "Average DEPT_ID", "Median DEPT_ID")}" +
                " FROM node_m ORDER BY node_m.Column_0 ASC",
                sql);
            Assert.DoesNotContain("median_row", sql);
        }

        [Fact]
        public void SummarizeWithoutGrouping()
        {
            var sql = Sql("m", Emp, Node("m", "Summarize", "Inputs", new[] { "e" }, "AggFunctions", new[] { "1" }, "AggColumnIndexes", new int[0]));

            Assert.Contains("node_m AS (SELECT COUNT(*) AS Column_0 FROM node_e)", sql);
            Assert.DoesNotContain("GROUP BY", sql);
        }

        [Fact]
        public void SummarizeMedianOfTextIsRefused()
        {
            Assert.Throws<QueryDefinitionException>(() => Sql("m", Emp, Node("m", "Summarize", "Inputs", new[] { "e" },
                "AggColumnIndexes", new[] { 1 }, "AggFunctions", new[] { "6" })));
        }

        [Fact]
        public void SnowflakeColumnTypesAreRecognised()
        {
            // Median accepts every Snowflake number type (and the driver's FIXED / REAL)...
            foreach (var type in new[] { "NUMBER", "FIXED", "FLOAT", "REAL", "DOUBLE", "INTEGER", "number" })
            {
                Assert.Contains("MEDIAN(", MedianSql(type));
            }
            // ... and refuses text, dates and booleans with a clear message.
            foreach (var type in new[] { "TEXT", "VARCHAR", "STRING", "TIMESTAMP_NTZ", "TIMESTAMP_LTZ", "TIMESTAMP_TZ", "DATE", "BOOLEAN", "VARIANT" })
            {
                Assert.Throws<QueryDefinitionException>(() => MedianSql(type));
            }
        }

        private static string MedianSql(string columnType)
        {
            var tables = new List<ITableInfo>
            {
                new MockTableInfo { DisplayName = "T", Columns = new List<IColumnInfo> { new MockColumnInfo { Name = "V", DataType = columnType } } },
            };
            var json = Json(Table("t", "T"), Node("m", "Summarize", "Inputs", new[] { "t" }, "AggColumnIndexes", new[] { 0 }, "AggFunctions", new[] { "6" }));
            return new Query(SF, json, tables).GetSql("m");
        }

        // ------------------------------------------------------------------ Extract

        private static Dictionary<string, object> Extract(int column, int startType, int endType,
            int startPosition = 0, string startSearch = null, int endPosition = 0, string endSearch = null) =>
            Node("x", "Extract", "Inputs", new[] { "e" }, "InputColumnIndex", column,
                "StartType", startType.ToString(), "StartPosition", startPosition, "StartSearch", startSearch,
                "EndType", endType.ToString(), "EndPosition", endPosition, "EndSearch", endSearch, "ResultColumnName", "Part");

        private static string Extracted(Dictionary<string, object> extract)
        {
            var sql = Sql("x", Emp, extract);
            var prefix = $"WITH node_e AS ({EmpBody}),node_x AS (SELECT *, ";
            var suffix = $" AS Column_6 FROM node_e )SELECT {Output(EmpNames.Concat(new[] { "Part" }).ToArray())} FROM node_x ORDER BY node_x.Column_0 ASC";
            Assert.StartsWith(prefix, sql);
            Assert.EndsWith(suffix, sql);
            return sql.Substring(prefix.Length, sql.Length - prefix.Length - suffix.Length);
        }

        private const string At = "CHARINDEX('@', Column_1)";

        [Theory]
        [InlineData(1, 1, 0, null, 0, null, "Column_1")]
        [InlineData(2, 1, 2, null, 0, null, "SUBSTRING(Column_1, 2, LENGTH(Column_1) - (2 - 1))")]
        [InlineData(1, 3, 0, null, 4, null, "SUBSTRING(Column_1, 1, 4)")]
        [InlineData(2, 2, 3, null, 8, null, "SUBSTRING(Column_1, 3, 8 - 3)")]
        [InlineData(3, 1, 0, "@", 0, null, "SUBSTRING(Column_1, " + At + ", LENGTH(Column_1) - (" + At + " - 1))")]
        [InlineData(4, 1, 0, "@", 0, null, "SUBSTRING(Column_1, " + At + " + 1, LENGTH(Column_1) - (" + At + " + 1 - 1))")]
        [InlineData(4, 4, 0, "@", 0, ".", "SUBSTRING(Column_1, " + At + " + 1, CHARINDEX('.', Column_1, " + At + " + 1) - (" + At + " + 1))")]
        [InlineData(1, 5, 0, null, 0, ".", "SUBSTRING(Column_1, 1, CHARINDEX('.', Column_1, 1) + 1 - (1))")]
        public void ExtractFromText(int startType, int endType, int startPosition, string startSearch, int endPosition, string endSearch, string expected)
        {
            Assert.Equal(expected, Extracted(Extract(1, startType, endType, startPosition, startSearch, endPosition, endSearch)));
        }

        [Theory]
        [InlineData(0)] // NUMBER
        [InlineData(3)] // TIMESTAMP_NTZ
        public void ExtractFromANonTextColumnCastsItToText(int column)
        {
            Assert.Equal($"SUBSTRING(CAST(Column_{column} AS VARCHAR), 1, 4)", Extracted(Extract(column, 1, 3, endPosition: 4)));
        }

        [Fact]
        public void ExtractSearchTextIsBound()
        {
            var command = Command("x", Emp, Extract(1, 3, 4, startSearch: "'; DROP TABLE x; --", endSearch: "\\"));

            Assert.DoesNotContain("DROP", command.Sql);
            Assert.Contains("SUBSTRING(Column_1, CHARINDEX(:1, Column_1), CHARINDEX(:2, Column_1, CHARINDEX(:1, Column_1)) - (CHARINDEX(:1, Column_1)))", command.Sql);
            Assert.Equal(new[] { ":1", ":2" }, command.Parameters.Select(p => p.Key));
            Assert.Equal(new[] { "'; DROP TABLE x; --", "\\" }, command.Parameters.Select(p => p.Value));
        }

        [Fact]
        public void ExtractedDateColumnIsText()
        {
            var x = Node(Build(Emp, Extract(3, 1, 3, endPosition: 4)), "x");
            Assert.Equal("VARCHAR", x.GetColumnTypes().Last());
        }

        // ------------------------------------------------------------------ Append

        [Fact]
        public void AppendCommonColumns()
        {
            var sql = Sql("a", Emp, Dept, Node("a", "Append", "Inputs", new[] { "e", "d" }, "IncludeUniqueColumns", false));

            Assert.Equal(
                $"WITH node_d AS ({DeptBody}),node_e AS ({EmpBody}),node_a AS (" +
                "SELECT node_e.Column_0 AS Column_0,node_e.Column_1 AS Column_1 FROM node_e" +
                " UNION ALL SELECT node_d.Column_0 AS Column_2,node_d.Column_1 AS Column_3 FROM node_d)" +
                $"SELECT {Output("ID", "NAME")} FROM node_a ORDER BY node_a.Column_0 ASC",
                sql);
        }

        [Fact]
        public void AppendAllColumnsPadsWithNull()
        {
            var sql = Sql("a", Dept, Table("o", "SALES.ORDERS"), Node("a", "Append", "Inputs", new[] { "d", "o" }, "IncludeUniqueColumns", true));

            Assert.Contains("SELECT node_d.Column_0 AS Column_0,node_d.Column_1 AS Column_1,NULL AS Column_2 FROM node_d" +
                            " UNION ALL SELECT node_o.Column_0 AS Column_3,NULL AS Column_4,node_o.Column_1 AS Column_5 FROM node_o", sql);
            Assert.EndsWith($"SELECT {Output("ID", "NAME", "TOTAL")} FROM node_a ORDER BY node_a.Column_0 ASC", sql);
        }

        // ------------------------------------------------------------------ bind parameters

        public static IEnumerable<object[]> Payloads() => SqlSafetyTests.Payloads.Select(p => new object[] { p });

        [Theory]
        [MemberData(nameof(Payloads))]
        public void FilterValuesAreBoundAsNumberedParameters(string payload)
        {
            var query = Build(Emp, EngineTestSupport.Filter("f", "e", 1, "EqualTo", payload),
                EngineTestSupport.Filter("g", "f", 1, "Contains", payload, caseSensitive: true));

            var fetch = query.GetCommand("g", 0, 10);
            Assert.Equal(new[] { ":1", ":2" }, fetch.Parameters.Select(p => p.Key));
            Assert.Equal(new[] { payload, "%" + payload + "%" }, fetch.Parameters.Select(p => p.Value));
            Assert.Contains("WHERE LOWER(node_e.Column_1 )= LOWER(:1))", fetch.Sql);
            Assert.Contains("WHERE node_f.Column_1 LIKE :2)", fetch.Sql);

            // The row count renders the node twice (WITH list + COUNT subquery, which reads node_f
            // from the WITH list): each use is its own parameter.
            var count = query.GetRowCountCommand("g");
            Assert.Equal(new[] { ":1", ":2", ":3" }, count.Parameters.Select(p => p.Key));
            Assert.Equal(new[] { payload, "%" + payload + "%", "%" + payload + "%" }, count.Parameters.Select(p => p.Value));

            foreach (var command in new[] { fetch, count })
            {
                Assert.DoesNotContain("@qtp", command.Sql);
                foreach (var p in command.Parameters)
                {
                    Assert.Contains(p.Key + ")", command.Sql);
                }
                if (payload.Length > 0) Assert.DoesNotContain(payload, command.Sql);
            }
        }

        [Fact]
        public void ParameterNumbersDontCollideAtTen()
        {
            // ":1" must not be read as the start of ":10": each placeholder is followed by a non-digit.
            var nodes = new List<object> { Emp };
            var input = "e";
            for (var i = 0; i < 11; i++)
            {
                nodes.Add(EngineTestSupport.Filter("f" + i, input, 1, "EqualTo", "v" + i, caseSensitive: true));
                input = "f" + i;
            }

            var command = Command(input, nodes.ToArray());

            Assert.Equal(Enumerable.Range(1, 11).Select(i => ":" + i), command.Parameters.Select(p => p.Key));
            Assert.Equal(Enumerable.Range(0, 11).Select(i => "v" + i), command.Parameters.Select(p => p.Value));
            foreach (var p in command.Parameters)
            {
                Assert.Matches(Regex.Escape(p.Key) + @"\)", command.Sql);
            }
        }

        [Fact]
        public void OtherDialectsKeepTheirParameterNames()
        {
            foreach (var d in new[] { DatabaseType.SQLServer, DatabaseType.PostgreSQL, DatabaseType.MySQL })
            {
                var command = new Query(d, Json(Table("e", "employees"), EngineTestSupport.Filter("f", "e", 1, "EqualTo", "x")), EngineTestSupport.Tables)
                    .GetCommand("f");
                Assert.Equal("@qtp0", Assert.Single(command.Parameters).Key);
            }
        }
    }
}
