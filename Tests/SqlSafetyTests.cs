using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Xunit;

namespace QueryTree.Engine.Tests
{
    /// <summary>
    /// Injection safety of the SQL the Engine generates: user-typed values are bind
    /// parameters (or correctly escaped literals in displayed SQL), names are quoted per
    /// dialect with the closing quote escaped, tables must exist in the schema, and node ids
    /// (written unquoted into aliases) are validated.
    /// </summary>
    public class SqlSafetyTests
    {
        public static readonly DatabaseType[] Dialects = { DatabaseType.SQLServer, DatabaseType.PostgreSQL, DatabaseType.MySQL };

        /// <summary>Values that would break out of a naively quoted literal in at least one dialect.</summary>
        public static readonly string[] Payloads =
        {
            "O'Brien",
            "x' OR '1'='1",
            "\\' OR 1=1 -- ",                     // MySQL: \' is an escaped quote, so doubling ' alone is not enough
            "a\\",                                 // trailing backslash would escape the closing quote in MySQL
            "-- comment",
            "'; DROP TABLE employees; --",
            "/* x */ ') OR 1=1 #",
            "Zoë 日本語 ✓ 🚀 Ω",
            "\"double\" `back` [bracket]",
            "",
        };

        public static IEnumerable<object[]> DialectPayloads() =>
            from d in Dialects from p in Payloads select new object[] { d, p };

        private static List<ITableInfo> Tables => new List<ITableInfo>
        {
            new MockTableInfo
            {
                DisplayName = "employees",
                Columns = new List<IColumnInfo>
                {
                    new MockColumnInfo { Name = "ID", DataType = "int" },              // 0
                    new MockColumnInfo { Name = "Name", DataType = "varchar" },        // 1
                    new MockColumnInfo { Name = "Salary", DataType = "decimal" },      // 2
                    new MockColumnInfo { Name = "Active", DataType = "bit" },          // 3
                    new MockColumnInfo { Name = "Hired", DataType = "datetime" },      // 4
                    new MockColumnInfo { Name = "we\"ird]na`me", DataType = "varchar" }, // 5
                }
            },
            new MockTableInfo
            {
                DisplayName = "hr.people",
                Columns = new List<IColumnInfo> { new MockColumnInfo { Name = "ID", DataType = "int" } }
            },
        };

        private static string Json(params object[] nodes) => JsonSerializer.Serialize(nodes);

        private static Dictionary<string, object> Table(string id = "t1", string table = "employees") =>
            new Dictionary<string, object> { ["Id"] = id, ["Type"] = "Data Table", ["Table"] = table };

        private static Dictionary<string, object> Filter(int column, string op, string value, string id = "f1", string input = "t1") =>
            new Dictionary<string, object>
            {
                ["Id"] = id, ["Type"] = "Filter", ["Inputs"] = new[] { input },
                ["FilterColumnIndex"] = column, ["Operator"] = op, ["FilterValue1"] = value
            };

        // ------------------------------------------------------------------ filter values

        [Theory]
        [MemberData(nameof(DialectPayloads))]
        public void FilterValue_OnTextColumn_IsBoundAsParameter(DatabaseType type, string payload)
        {
            var query = new Query(type, Json(Table(), Filter(1, "EqualTo", payload)), Tables);

            var fetch = query.GetCommand("f1", 0, 10);
            var parameter = Assert.Single(fetch.Parameters);
            Assert.Equal("@qtp0", parameter.Key);

            // The SQL Server / PostgreSQL row count renders the node twice (WITH list + COUNT
            // subquery); each use gets its own parameter.
            foreach (var command in new[] { fetch, query.GetRowCountCommand("f1") })
            {
                Assert.NotEmpty(command.Parameters);
                foreach (var p in command.Parameters)
                {
                    Assert.Equal(payload, p.Value);              // verbatim: quotes, backslashes, --, unicode
                    Assert.Contains(p.Key, command.Sql);
                }
                if (payload.Length > 0) Assert.DoesNotContain(payload, command.Sql);
            }
        }

        [Theory]
        [InlineData("StartsWith", "{0}%")]
        [InlineData("EndsWith", "%{0}")]
        [InlineData("Contains", "%{0}%")]
        [InlineData("DoesNotContain", "%{0}%")]
        public void FilterValue_LikePattern_IsBoundAsParameter(string op, string pattern)
        {
            foreach (var type in Dialects)
            {
                foreach (var payload in Payloads)
                {
                    var command = new Query(type, Json(Table(), Filter(1, op, payload)), Tables).GetCommand("f1");
                    Assert.Equal(string.Format(pattern, payload), Assert.Single(command.Parameters).Value);
                }
            }
        }

        [Theory]
        [MemberData(nameof(DialectPayloads))]
        public void FilterValue_InDisplayedSql_IsAnEscapedLiteral(DatabaseType type, string payload)
        {
            var sql = new Query(type, Json(Table(), Filter(1, "EqualTo", payload)), Tables).GetSql("f1");
            var literal = SqlDialect.StringLiteral(type, payload);

            Assert.Contains(literal, sql);
            Assert.DoesNotContain("@qtp", sql);
            // The literal decodes back to the payload and ends exactly where it should.
            Assert.Equal(payload, DecodeLiteral(type, literal, out var consumed));
            Assert.Equal(literal.Length, consumed);
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer, "it's", "N'it''s'")]
        [InlineData(DatabaseType.SQLServer, "a\\' --", "N'a\\'' --'")]
        [InlineData(DatabaseType.SQLServer, "Zoë ✓", "N'Zoë ✓'")]
        [InlineData(DatabaseType.PostgreSQL, "it's", "'it''s'")]
        [InlineData(DatabaseType.PostgreSQL, "a\\' --", "E'a\\\\'' --'")]
        [InlineData(DatabaseType.PostgreSQL, "Zoë ✓", "'Zoë ✓'")]
        [InlineData(DatabaseType.MySQL, "it's", "'it''s'")]
        [InlineData(DatabaseType.MySQL, "a\\' --", "'a\\\\'' --'")]
        [InlineData(DatabaseType.MySQL, "Zoë ✓", "'Zoë ✓'")]
        public void StringLiteral_EscapesPerDialect(DatabaseType type, string value, string expected)
        {
            Assert.Equal(expected, SqlDialect.StringLiteral(type, value));
        }

        [Theory]
        [InlineData("5", "> 5")]
        [InlineData("-2.50", "> -2.50")]
        [InlineData("1e3", "> 1000")]
        public void FilterValue_OnNumberColumn_ValidNumberIsRenderedAsNumber(string value, string expected)
        {
            foreach (var type in Dialects)
            {
                var command = new Query(type, Json(Table(), Filter(0, "GreaterThan", value)), Tables).GetCommand("f1");
                Assert.Contains("Column_0 " + expected, command.Sql);
                Assert.Empty(command.Parameters);
            }
        }

        [Theory]
        [InlineData("0 OR 1=1")]
        [InlineData("1; DROP TABLE employees")]
        [InlineData("1 --")]
        [InlineData("1) UNION SELECT password FROM users --")]
        public void FilterValue_OnNumberColumn_NonNumberIsBoundAsParameter(string value)
        {
            // Previously number-typed columns got the raw value with no quoting at all.
            foreach (var type in Dialects)
            {
                var command = new Query(type, Json(Table(), Filter(0, "GreaterThan", value)), Tables).GetCommand("f1");
                Assert.Equal(value, Assert.Single(command.Parameters).Value);
                Assert.Contains("Column_0 > @qtp0", command.Sql);
                Assert.DoesNotContain(value, command.Sql);
            }
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer, "true", "= 1")]
        [InlineData(DatabaseType.SQLServer, "No", "= 0")]
        [InlineData(DatabaseType.MySQL, "1", "= 1")]
        [InlineData(DatabaseType.PostgreSQL, "yes", "= TRUE")]
        [InlineData(DatabaseType.PostgreSQL, "1 OR 1=1", "= FALSE")]
        public void FilterValue_OnBoolColumn_IsRenderedAsBooleanLiteral(DatabaseType type, string value, string expected)
        {
            var command = new Query(type, Json(Table(), Filter(3, "EqualTo", value)), Tables).GetCommand("f1");
            Assert.Contains("Column_3 " + expected, command.Sql);
            Assert.Empty(command.Parameters);
        }

        [Fact]
        public void FilterValue_OnBoolColumn_UnrecognisedValueIsBoundAsParameter()
        {
            var command = new Query(DatabaseType.SQLServer, Json(Table(), Filter(3, "EqualTo", "1 OR 1=1")), Tables).GetCommand("f1");
            Assert.Equal("1 OR 1=1", Assert.Single(command.Parameters).Value);
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer)]
        [InlineData(DatabaseType.PostgreSQL)]
        [InlineData(DatabaseType.MySQL)]
        public void FilterValue_OnDateColumn_IsBoundAsParameter(DatabaseType type)
        {
            var command = new Query(type, Json(Table(), Filter(4, "GreaterThan", "2017-01-01' OR '1'='1")), Tables).GetCommand("f1");
            Assert.Equal("2017-01-01' OR '1'='1", Assert.Single(command.Parameters).Value);
            Assert.Contains("Column_4 > @qtp0", command.Sql);
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer)]
        [InlineData(DatabaseType.PostgreSQL)]
        [InlineData(DatabaseType.MySQL)]
        public void FilterValue_SameValueTwice_GetsOneParameterPerUse(DatabaseType type)
        {
            // Two chained filters with the same value (the SPA stores multi-condition filters as chains).
            var json = Json(Table(), Filter(1, "EqualTo", "x'y"), Filter(5, "DoesNotEqual", "x'y", id: "f2", input: "f1"));
            var command = new Query(type, json, Tables).GetCommand("f2");
            Assert.Equal(new[] { "@qtp0", "@qtp1" }, command.Parameters.Select(p => p.Key));
            Assert.All(command.Parameters, p => Assert.Equal("x'y", p.Value));
            Assert.Contains("@qtp0", command.Sql);
            Assert.Contains("@qtp1", command.Sql);
        }

        [Fact]
        public void FilterValue_SameValueOnTextAndDateColumns_PostgreSQL_UsesSeparateParameters()
        {
            // PostgreSQL infers one type per (untyped) parameter: sharing one between a text and a
            // date comparison fails with "operator does not exist: date >= text".
            var json = Json(Table(), Filter(1, "EqualTo", "2024-01-01"), Filter(4, "GreaterThanOrEqualTo", "2024-01-01", id: "f2", input: "f1"));
            var command = new Query(DatabaseType.PostgreSQL, json, Tables).GetCommand("f2");
            Assert.Equal(2, command.Parameters.Count);
            Assert.Equal(2, command.Parameters.Select(p => p.Key).Distinct().Count());
            Assert.All(command.Parameters, p => Assert.Equal("2024-01-01", p.Value));
            Assert.Contains("Column_4 >= @qtp1", command.Sql);
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer)]
        [InlineData(DatabaseType.PostgreSQL)]
        [InlineData(DatabaseType.MySQL)]
        public void LastNDays_NegativeValue_DoesNotStartAComment(DatabaseType type)
        {
            // "-{days}" with days = -5 used to give "BETWEEN --5 AND -1": the rest became a comment.
            var sql = new Query(type, Json(Table(), Filter(4, "LastNDays", "-5")), Tables).GetSql("f1");
            Assert.DoesNotContain("--", sql);
            Assert.Contains("BETWEEN 5 AND -1", sql);

            var next = new Query(type, Json(Table(), Filter(4, "NextNDays", "-2147483648")), Tables).GetSql("f1");
            Assert.Contains("BETWEEN 0 AND -2147483649", next);
        }

        [Theory]
        [InlineData("LastNDays", "1; DROP TABLE employees")]
        [InlineData("LastNDays", "1 OR 1=1")]
        [InlineData("NextNDays", "1) UNION SELECT password FROM users --")]
        public void NDays_NonInteger_IsRefused(string op, string value)
        {
            // Never reaches the SQL: the query is refused before any is built.
            foreach (var type in Dialects)
            {
                var query = new Query(type, Json(Table(), Filter(4, op, value)), Tables);
                Assert.Throws<QueryDefinitionException>(() => query.GetSql("f1"));
                Assert.Throws<QueryDefinitionException>(() => query.GetCommand("f1"));
                Assert.Throws<QueryDefinitionException>(() => query.GetRowCountCommand("f1"));
            }
        }

        // ------------------------------------------------------------------ extract

        [Theory]
        [MemberData(nameof(DialectPayloads))]
        public void ExtractSearchText_IsBoundAsParameter(DatabaseType type, string payload)
        {
            if (payload.Length == 0) return;
            var extract = new Dictionary<string, object>
            {
                ["Id"] = "x1", ["Type"] = "Extract", ["Inputs"] = new[] { "t1" }, ["InputColumnIndex"] = 1,
                ["StartType"] = "3", ["StartSearch"] = payload,          // OnFirstOccurrenceOf
                ["EndType"] = "5", ["EndSearch"] = payload + "!",        // AfterNextOccurrenceOf
                ["ResultColumnName"] = "Part"
            };
            var command = new Query(type, Json(Table(), extract), Tables).GetCommand("x1");

            Assert.Equal(new[] { payload, payload + "!" }, command.Parameters.Select(p => p.Value));
            Assert.DoesNotContain(payload, command.Sql);
        }

        // ------------------------------------------------------------------ identifiers

        [Theory]
        [InlineData(DatabaseType.SQLServer, "a]b", "[a]]b]")]
        [InlineData(DatabaseType.SQLServer, "x] FROM t; DROP TABLE t; --", "[x]] FROM t; DROP TABLE t; --]")]
        [InlineData(DatabaseType.PostgreSQL, "a\"b", "\"a\"\"b\"")]
        [InlineData(DatabaseType.PostgreSQL, "x\" FROM t; DROP TABLE t; --", "\"x\"\" FROM t; DROP TABLE t; --\"")]
        [InlineData(DatabaseType.MySQL, "a`b", "`a``b`")]
        [InlineData(DatabaseType.MySQL, "x` FROM t; DROP TABLE t; --", "`x`` FROM t; DROP TABLE t; --`")]
        [InlineData(DatabaseType.MySQL, "Zoë ✓", "`Zoë ✓`")]
        public void QuoteIdentifier_EscapesTheClosingQuote(DatabaseType type, string name, string expected)
        {
            Assert.Equal(expected, SqlDialect.QuoteIdentifier(type, name));
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer, "hr.people", "[hr].[people]")]
        [InlineData(DatabaseType.SQLServer, "a]b.c", "[a]]b].[c]")]
        [InlineData(DatabaseType.PostgreSQL, "hr.people", "\"hr\".\"people\"")]
        [InlineData(DatabaseType.PostgreSQL, "a\"b", "\"a\"\"b\"")]
        [InlineData(DatabaseType.MySQL, "a`b", "`a``b`")]
        public void QuoteTableName_EscapesEachPart(DatabaseType type, string table, string expected)
        {
            Assert.Equal(expected, SqlDialect.QuoteTableName(type, table));
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer)]
        [InlineData(DatabaseType.PostgreSQL)]
        [InlineData(DatabaseType.MySQL)]
        public void ColumnAlias_IsQuotedWithClosingQuoteEscaped(DatabaseType type)
        {
            const string alias = "x] \" ` FROM employees; DROP TABLE employees; --";
            var select = new Dictionary<string, object>
            {
                ["Id"] = "s1", ["Type"] = "Select", ["Inputs"] = new[] { "t1" },
                ["IncludedColumnIndexes"] = new[] { 0 }, ["ColumnAliases"] = new[] { alias }
            };
            var sql = new Query(type, Json(Table(), select), Tables).GetCommand("s1").Sql;
            Assert.Contains("Column_0 AS " + SqlDialect.QuoteIdentifier(type, alias), sql);
        }

        [Theory]
        [InlineData(DatabaseType.SQLServer, "table_t1.[we\"ird]]na`me]")]
        [InlineData(DatabaseType.PostgreSQL, "table_t1.\"we\"\"ird]na`me\"")]
        [InlineData(DatabaseType.MySQL, "table_t1.`we\"ird]na``me`")]
        public void SchemaColumnNames_AreQuotedWithClosingQuoteEscaped(DatabaseType type, string expected)
        {
            var sql = new Query(type, Json(Table()), Tables).GetSql("t1");
            Assert.Contains(expected, sql);
        }

        [Theory]
        [InlineData("employees] AS t; DROP TABLE employees; --")]
        [InlineData("employees\" AS t; DROP TABLE employees; --")]
        [InlineData("employees` AS t; DROP TABLE employees; --")]
        [InlineData("missing")]
        public void UnknownTable_IsRefused(string table)
        {
            foreach (var type in Dialects)
            {
                // Refused when the node's SQL is built, not when the graph is loaded.
                var query = new Query(type, Json(Table(table: table), Filter(1, "EqualTo", "a")), Tables);
                foreach (Action build in new Action[]
                {
                    () => query.GetSql("t1"), () => query.GetCommand("t1", 0, 10),
                    () => query.GetRowCountSql("t1"), () => query.GetRowCountCommand("t1"),
                    () => query.GetCommand("f1", 0, 10), () => query.GetRowCountCommand("f1"),
                })
                {
                    var ex = Assert.Throws<QueryDefinitionException>(build);
                    Assert.Contains("does not exist", ex.Message);
                }
            }
        }

        [Fact]
        public void OrphanNodeOnUnknownTable_DoesNotBreakOtherNodes()
        {
            foreach (var type in Dialects)
            {
                // A leftover node on a dropped/renamed table, not an input of the selected node.
                var json = Json(Table("t1"), Filter(1, "EqualTo", "a", id: "f1", input: "t1"), Table("old", table: "dropped_table"));
                var query = new Query(type, json, Tables);

                var fetch = query.GetCommand("f1", 0, 10);
                Assert.DoesNotContain("dropped_table", fetch.Sql);
                Assert.DoesNotContain("dropped_table", query.GetRowCountCommand("f1").Sql);
                Assert.DoesNotContain("dropped_table", query.GetSql("t1"));

                var ex = Assert.Throws<QueryDefinitionException>(() => query.GetCommand("old", 0, 10));
                Assert.Contains("does not exist", ex.Message);
            }
        }

        [Fact]
        public void UnknownSelectedNode_IsRefused()
        {
            var query = new Query(DatabaseType.PostgreSQL, Json(Table()), Tables);
            Assert.Throws<QueryDefinitionException>(() => query.GetCommand("nope", 0, 10));
            Assert.Throws<QueryDefinitionException>(() => query.GetRowCountCommand("nope"));
        }

        [Fact]
        public void SchemaQualifiedTable_IsQuotedPerPart()
        {
            var sql = new Query(DatabaseType.SQLServer, Json(Table(table: "hr.people")), Tables).GetSql("t1");
            Assert.Contains("FROM [hr].[people] AS table_t1", sql);
        }

        // ------------------------------------------------------------------ node ids

        [Theory]
        [InlineData("1 AS (SELECT 1); DROP TABLE employees; --")]
        [InlineData("a b")]
        [InlineData("a;b")]
        [InlineData("a.b")]
        [InlineData("x\"y")]
        [InlineData("x`y")]
        [InlineData("x]y")]
        [InlineData("a/*")]
        [InlineData("ünï")]
        [InlineData("")]
        [InlineData("abc\n")]
        [InlineData("abc\r\n")]
        [InlineData("\nabc")]
        [InlineData("a_with_row_num")]
        [InlineData("A-WITH-ROW-NUM")]
        [InlineData("12345678901234567890123456789012345678901")] // 41 characters
        public void UnsafeNodeId_IsRefused(string id)
        {
            Assert.False(QueryDefinitionValidator.IsSafeNodeId(id));
            var json = Json(Table(id));
            Assert.Throws<QueryDefinitionException>(() => new Query(DatabaseType.PostgreSQL, json, Tables));
            Assert.NotNull(QueryDefinitionValidator.ValidateNodes(json));
        }

        [Fact]
        public void NonStringOrMissingNodeId_IsRefused()
        {
            Assert.Throws<QueryDefinitionException>(() => new Query(DatabaseType.MySQL, "[{\"Id\":1,\"Type\":\"Data Table\",\"Table\":\"employees\"}]", Tables));
            Assert.Throws<QueryDefinitionException>(() => new Query(DatabaseType.MySQL, "[{\"Type\":\"Data Table\",\"Table\":\"employees\"}]", Tables));
            Assert.NotNull(QueryDefinitionValidator.ValidateNodes("[{\"Id\":1}]"));
            Assert.NotNull(QueryDefinitionValidator.ValidateNodes("[{\"Type\":\"Sort\"}]"));
            Assert.NotNull(QueryDefinitionValidator.ValidateNodes("[\"a\"]"));
        }

        [Theory]
        [InlineData("abc", "ABC")]
        [InlineData("aBc", "AbC")]
        [InlineData("a-b", "a_b")]
        [InlineData("x", "x")]
        public void NodeIds_ThatClashIgnoringCase_AreRefused(string first, string second)
        {
            var json = Json(Table(first), Filter(1, "EqualTo", "a", id: second, input: first));
            var ex = Assert.Throws<QueryDefinitionException>(() => new Query(DatabaseType.PostgreSQL, json, Tables));
            Assert.Contains("unique", ex.Message);
            Assert.NotNull(QueryDefinitionValidator.ValidateNodes(json));
        }

        [Theory]
        [InlineData("1")]
        [InlineData("aB3xYz")]                                  // SPA base58 id
        [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e")]    // legacy GUID id
        [InlineData("node_1")]
        public void SafeNodeIds_AreAccepted(string id)
        {
            Assert.True(QueryDefinitionValidator.IsSafeNodeId(id));
            Assert.Null(QueryDefinitionValidator.ValidateNodes(Json(Table(id))));
            var sql = new Query(DatabaseType.PostgreSQL, Json(Table(id)), Tables).GetSql(id);
            Assert.Contains("table_" + id.Replace("-", "_"), sql);
        }

        [Theory]
        [InlineData("{\"Nodes\":[],\"SelectedNodeId\":\"a\"}", true)]
        [InlineData("{\"Nodes\":[{\"Id\":\"a\",\"Type\":\"Data Table\"}],\"SelectedNodeId\":\"a\",\"Builder\":\"wizard\"}", true)]
        [InlineData("{\"SelectedNodeId\":null}", true)]
        [InlineData("not json", false)]
        [InlineData("[1,2]", false)]
        [InlineData("{\"Nodes\":{}}", false)]
        [InlineData("{\"Nodes\":[{\"Id\":\"a;--\"}]}", false)]
        [InlineData("{\"Nodes\":[{\"Id\":\"a\"},{\"Id\":\"A\"}]}", false)]
        [InlineData("{\"Nodes\":[],\"SelectedNodeId\":5}", false)]
        public void ValidateDefinition_ChecksShapeAndIds(string definition, bool ok)
        {
            Assert.Equal(ok, QueryDefinitionValidator.ValidateDefinition(definition) == null);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// Reads one string literal from the start of <paramref name="sql"/> the way the dialect's
        /// parser would (MySQL and PostgreSQL E'' strings honour backslash escapes), returning the
        /// value and how many characters the literal spans.
        /// </summary>
        private static string DecodeLiteral(DatabaseType type, string sql, out int consumed)
        {
            int i = 0;
            bool backslashEscapes = type == DatabaseType.MySQL;
            if (type == DatabaseType.SQLServer && sql.StartsWith("N'")) i = 1;
            if (type == DatabaseType.PostgreSQL && sql.StartsWith("E'")) { i = 1; backslashEscapes = true; }

            Assert.Equal('\'', sql[i]);
            i++;
            var value = new StringBuilder();
            while (i < sql.Length)
            {
                char c = sql[i];
                if (backslashEscapes && c == '\\')
                {
                    char next = sql[i + 1];
                    value.Append(next == '0' ? '\0' : next);
                    i += 2;
                }
                else if (c == '\'')
                {
                    if (i + 1 < sql.Length && sql[i + 1] == '\'') { value.Append('\''); i += 2; }
                    else { consumed = i + 1; return value.ToString(); }
                }
                else { value.Append(c); i++; }
            }
            throw new Xunit.Sdk.XunitException("unterminated literal: " + sql);
        }
    }
}
