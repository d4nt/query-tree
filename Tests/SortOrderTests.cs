using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static QueryTree.Engine.Tests.EngineTestSupport;

namespace QueryTree.Engine.Tests
{
    /// <summary>
    /// A Sort node's order must reach the final result when other nodes follow it. Its ORDER BY
    /// can't be left inside a derived table or CTE: SQL treats those as unordered, and MySQL
    /// drops the ORDER BY once the outer query filters or joins (seen against MySQL 8.4). So the
    /// order is carried through row-preserving nodes and written once, on the outermost query.
    /// </summary>
    public class SortOrderTests
    {
        private const DatabaseType MY = DatabaseType.MySQL;

        /// <summary>employees sorted by Name descending, then ID ascending.</summary>
        private static Dictionary<string, object> SortByNameThenId(string id = "s", string input = "e") =>
            Node(id, "Sort", "Inputs", new[] { input }, "SortColumns", new[] { "Name", "ID" }, "SortDirections", new[] { false, true });

        private static Dictionary<string, object> Select(string id, string input, params int[] columns) =>
            Node(id, "Select", "Inputs", new[] { input }, "IncludedColumnIndexes", columns);

        /// <summary>The final ORDER BY terms (unqualified), checking that it is the only ORDER BY and
        /// that it is on the outermost query: never inside the MySQL derived table.</summary>
        private static string FinalOrder(DatabaseType d, string sql)
        {
            var at = sql.IndexOf(" ORDER BY ", StringComparison.Ordinal);
            Assert.True(at >= 0, "No ORDER BY in: " + sql);

            var order = sql.Substring(at + " ORDER BY ".Length);
            if (d == MY)
            {
                Assert.Contains(") AS results ORDER BY ", sql);
                Assert.Equal(sql.LastIndexOf(" ORDER BY ", StringComparison.Ordinal), at);
                var limit = order.IndexOf(" LIMIT ", StringComparison.Ordinal);
                order = limit >= 0 ? order.Substring(0, limit) : order;
                Assert.All(order.Split(','), term => Assert.StartsWith("results.Column_", term));
                return order.Replace("results.", "");
            }

            // SQL Server / PostgreSQL: the ROW_NUMBER() window (paging) and the final ORDER BY.
            Assert.EndsWith(order, sql);
            return order;
        }

        public static IEnumerable<object[]> Chains()
        {
            var cases = new (string Name, string Target, object[] Nodes, string Order)[]
            {
                ("Sort", "s", new object[] { Employees, SortByNameThenId() }, "Column_1 DESC,Column_0 ASC"),
                ("Sort > Filter", "f", new object[] { Employees, SortByNameThenId(), Filter("f", "s", 0, "GreaterThan", "1") }, "Column_1 DESC,Column_0 ASC"),
                ("Sort > Filter > Filter", "g", new object[] { Employees, SortByNameThenId(), Filter("f", "s", 0, "GreaterThan", "1"), Filter("g", "f", 1, "StartsWith", "S") }, "Column_1 DESC,Column_0 ASC"),
                // Select moves the columns: Name is now Column_0, ID Column_2.
                ("Sort > Select", "x", new object[] { Employees, SortByNameThenId(), Select("x", "s", 3, 1, 0) }, "Column_1 DESC,Column_2 ASC"),
                ("Sort > Filter > Select", "x", new object[] { Employees, SortByNameThenId(), Filter("f", "s", 0, "GreaterThan", "1"), Select("x", "f", 1, 0) }, "Column_0 DESC,Column_1 ASC"),
                // The tie-breaker (ID) isn't selected: the order keeps the keys before it.
                ("Sort > Select without the second key", "x", new object[] { Employees, SortByNameThenId(), Select("x", "s", 3, 1) }, "Column_1 DESC"),
                // The first key isn't selected: the order can't be written, so the default applies.
                ("Sort > Select without the first key", "x", new object[] { Employees, SortByNameThenId(), Select("x", "s", 0, 3) }, "Column_0 ASC"),
                ("Sort > Join (left)", "j", new object[] { Employees, Departments, SortByNameThenId(), Join("j", "s", "d", "Inner") }, "Column_1 DESC,Column_0 ASC"),
                ("Sort > Join (left, full outer)", "j", new object[] { Employees, Departments, SortByNameThenId(), Join("j", "s", "d", "FullOuter") }, "Column_1 DESC,Column_0 ASC"),
                // departments sorted by Name: its columns follow the 6 employees columns.
                ("Sort > Join (right)", "j", new object[] { Employees, Departments, Node("s", "Sort", "Inputs", new[] { "d" }, "SortColumns", new[] { "Name" }, "SortDirections", new[] { false }), Join("j", "e", "s", "Inner") }, "Column_7 DESC"),
                ("Sort > Join > Select", "x", new object[] { Employees, Departments, SortByNameThenId(), Join("j", "s", "d", "Inner"), Select("x", "j", 7, 1, 0) }, "Column_1 DESC,Column_2 ASC"),
                ("Sort > Extract", "x", new object[] { Employees, SortByNameThenId(), Node("x", "Extract", "Inputs", new[] { "s" }, "InputColumnIndex", 1, "StartType", "1", "EndType", "1", "ResultColumnName", "Part") }, "Column_1 DESC,Column_0 ASC"),
                // A later Sort replaces the earlier order.
                ("Sort > Filter > Sort", "t", new object[] { Employees, SortByNameThenId(), Filter("f", "s", 0, "GreaterThan", "1"), Node("t", "Sort", "Inputs", new[] { "f" }, "SortColumns", new[] { "Hired" }, "SortDirections", new[] { true }) }, "Column_3 ASC"),
                // A Sort whose columns are all gone keeps the order from further up.
                ("Sort > Sort on a missing column", "t", new object[] { Employees, SortByNameThenId(), Node("t", "Sort", "Inputs", new[] { "s" }, "SortColumns", new[] { "Gone" }, "SortDirections", new[] { true }) }, "Column_1 DESC,Column_0 ASC"),
                // Grouping replaces the rows: its own default order applies.
                ("Sort > Summarize", "m", new object[] { Employees, SortByNameThenId(), Node("m", "Summarize", "Inputs", new[] { "s" }, "GroupByColumnIndexes", new[] { 2 }, "AggColumnIndexes", new[] { 0 }, "AggFunctions", new[] { "1" }) }, "Column_0 ASC"),
                // Without a Sort, nothing changes: the fetched node's first column.
                ("Select (no Sort)", "x", new object[] { Employees, Select("x", "e", 1, 0) }, "Column_0 ASC"),
                ("Filter (no Sort)", "f", new object[] { Employees, Filter("f", "e", 0, "GreaterThan", "1") }, "Column_0 ASC"),
            };

            return from c in cases from d in Dialects select new object[] { c.Name, d, c.Target, c.Nodes, c.Order };
        }

        [Theory]
        [MemberData(nameof(Chains))]
        public void TheSortOrderReachesTheFinalResult(string chain, DatabaseType d, string target, object[] nodes, string order)
        {
            var query = BuildQuery(d, nodes);

            foreach (var sql in new[] { query.GetSql(target), query.GetCommand(target).Sql })
            {
                Assert.True(order == FinalOrder(d, sql), $"{chain} ({d}): expected ORDER BY {order} in {sql}");
            }
        }

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void APageOfAFilteredSortIsTakenInTheSortOrder(DatabaseType d)
        {
            var sql = BuildQuery(d, Employees, SortByNameThenId(), Filter("f", "s", 0, "GreaterThan", "1")).GetCommand("f", 2, 3).Sql;

            if (d == MY)
            {
                Assert.EndsWith(") AS results ORDER BY results.Column_1 DESC,results.Column_0 ASC LIMIT 2, 3", sql);
            }
            else
            {
                Assert.Contains("ROW_NUMBER() OVER (ORDER BY Column_1 DESC,Column_0 ASC) AS ROW_NUM FROM node_f)", sql);
                Assert.EndsWith("WHERE row_num BETWEEN 3 AND 5 ORDER BY Column_1 DESC,Column_0 ASC", sql);
            }
        }

        [Fact]
        public void MySqlQualifiesTheOrderSoAnOutputColumnNamedLikeOneCantCaptureIt()
        {
            // Output column "Column_1" is the input's Column_0 (ID): an unqualified "ORDER BY
            // Column_1" would sort by the select alias, i.e. by ID instead of by Name.
            var sql = Sql(MY, "x", Employees, SortByNameThenId(),
                Node("x", "Select", "Inputs", new[] { "s" }, "IncludedColumnIndexes", new[] { 0, 1 }, "ColumnAliases", new[] { "Column_1", null }));

            Assert.StartsWith("SELECT Column_0 AS `Column_1`,Column_1 AS `Name` FROM (", sql);
            Assert.EndsWith(") AS results ORDER BY results.Column_1 DESC,results.Column_0 ASC", sql);
        }
    }
}
