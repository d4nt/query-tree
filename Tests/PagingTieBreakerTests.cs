using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static QueryTree.Engine.Tests.EngineTestSupport;

namespace QueryTree.Engine.Tests
{
    /// <summary>
    /// A page is ordered by the sort keys, then by every other column that is known to be
    /// orderable: with ties left open, the database may order them differently for each page, so
    /// rows repeat or go missing (seen on MySQL and SQL Server).
    /// </summary>
    public class PagingTieBreakerTests
    {
        private const DatabaseType SS = DatabaseType.SQLServer, PG = DatabaseType.PostgreSQL, MY = DatabaseType.MySQL, SF = DatabaseType.Snowflake;

        private static readonly DatabaseType[] All = { SS, PG, MY, SF };

        private static MockTableInfo TableOf(string name, params string[] types) => new MockTableInfo
        {
            DisplayName = name,
            Columns = types.Select((t, i) => (IColumnInfo)new MockColumnInfo { Name = "c" + i, DataType = t }).ToList()
        };

        private static Dictionary<string, object> SortBy(string id, string input, string column) =>
            Node(id, "Sort", "Inputs", new[] { input }, "SortColumns", new[] { column }, "SortDirections", new[] { false });

        /// <summary>The ORDER BY of a page of <paramref name="target"/>, unqualified; on SQL Server
        /// and PostgreSQL also checks that ROW_NUMBER() and the final ORDER BY agree.</summary>
        private static string PageOrder(DatabaseType d, string target, ITableInfo[] tables, params object[] nodes)
        {
            var sql = new Query(d, Json(nodes), tables).GetCommand(target, 20, 10).Sql;
            var order = sql.Substring(sql.LastIndexOf(" ORDER BY ", StringComparison.Ordinal) + " ORDER BY ".Length);
            var qualifier = d == MY ? "results." : d == SF ? $"node_{target}." : $"node_{target}_with_row_num.";
            if (d == MY || d == SF) order = order.Substring(0, order.IndexOf(" LIMIT ", StringComparison.Ordinal));

            Assert.DoesNotMatch(@"(^|[,(])Column_", order);
            order = order.Replace(qualifier, "");
            if (d == SS || d == PG) Assert.Contains($"ROW_NUMBER() OVER (ORDER BY {order}) AS ROW_NUM FROM node_{target})", sql);
            return order;
        }

        /// <summary>MySQL compares text by its start (see TieBreakForType).</summary>
        private static string Prefix(int column) => $"SUBSTRING(Column_{column},1,100) ASC";

        private static string Asc(params int[] columns) => string.Join(",", columns.Select(c => $"Column_{c} ASC"));

        [Fact]
        public void ThePageOrderIsTheSortKeysThenTheOtherColumns_EachOnce()
        {
            var tables = new ITableInfo[] { TableOf("t", "int", "varchar", "int", "date") };
            foreach (var d in All)
            {
                var text = d == MY ? Prefix(1) : Asc(1);
                Assert.Equal($"Column_2 DESC,{Asc(0)},{text},{Asc(3)}", PageOrder(d, "s", tables, Table("e", "t"), SortBy("s", "e", "c2")));
                Assert.Equal($"{Asc(0)},{text},{Asc(2, 3)}", PageOrder(d, "e", tables, Table("e", "t")));
                // the user's own sort column is never shortened
                Assert.Equal("Column_1 DESC," + Asc(0, 2, 3), PageOrder(d, "s", tables, Table("e", "t"), SortBy("s", "e", "c1")));
            }
        }

        [Fact]
        public void AnUnpagedQueryKeepsOnlyTheSortKeys()
        {
            var tables = new ITableInfo[] { TableOf("t", "int", "varchar") };
            foreach (var d in All)
            {
                var sql = new Query(d, Json(Table("e", "t"), SortBy("s", "e", "c1")), tables).GetCommand("s").Sql;
                Assert.EndsWith("Column_1 DESC", sql);
            }
        }

        [Theory]
        [InlineData(SS, "text", false)]
        [InlineData(SS, "ntext", false)]
        [InlineData(SS, "image", false)]
        [InlineData(SS, "geography", false)]
        [InlineData(SS, "geometry", false)]
        [InlineData(SS, "xml", true)] // read as NVARCHAR(MAX)
        [InlineData(SS, "nvarchar", true)]
        [InlineData(SS, "uniqueidentifier", true)]
        [InlineData(SS, "datetimeoffset", true)]
        [InlineData(PG, "json", false)]
        [InlineData(PG, "point", false)]
        [InlineData(PG, "ARRAY", false)]
        [InlineData(PG, "xid", false)]
        [InlineData(PG, "xml", true)] // read as text, as USER-DEFINED is
        [InlineData(PG, "USER-DEFINED", true)]
        [InlineData(PG, "text", true)]
        [InlineData(PG, "jsonb", true)]
        [InlineData(PG, "timestamp with time zone", true)]
        [InlineData(MY, "json", false)]
        [InlineData(MY, "geometry", false)]
        [InlineData(MY, "longblob", false)]
        [InlineData(MY, "decimal", true)]
        [InlineData(MY, "datetime", true)]
        [InlineData(MY, "time", true)]
        [InlineData(MY, "bit", true)]
        [InlineData(MY, "enum", true)]
        [InlineData(SF, "VECTOR", false)]
        [InlineData(SF, "MAP", false)]
        [InlineData(SF, "VARIANT", true)] // read with TO_VARCHAR
        [InlineData(SF, "TIMESTAMP_NTZ", true)]
        [InlineData(SF, "BINARY", true)]
        [InlineData(SF, "TEXT", true)]
        [InlineData(SS, "some_new_type", false)]
        [InlineData(PG, "", false)]
        public void AColumnThatMayNotBeOrderableIsNotATieBreaker(DatabaseType d, string type, bool orderable)
        {
            var tables = new ITableInfo[] { TableOf("t", "int", type, "int") };

            Assert.Equal("Column_2 DESC," + (orderable ? Asc(0, 1) : Asc(0)), PageOrder(d, "s", tables, Table("e", "t"), SortBy("s", "e", "c2")));
        }

        /// <summary>
        /// MySQL puts whole sort keys in its sort buffer: one 20,000-character text there fails with
        /// "Out of sort memory" (seen on MySQL 8.4), in a report that would otherwise work.
        /// </summary>
        [Theory]
        [InlineData("varchar")]
        [InlineData("text")]
        [InlineData("longtext")]
        [InlineData("varbinary")]
        public void MySqlTextBreaksTiesByItsStart(string type)
        {
            var tables = new ITableInfo[] { TableOf("t", "int", type, "int") };

            Assert.Equal($"Column_2 DESC,{Asc(0)},{Prefix(1)}", PageOrder(MY, "s", tables, Table("e", "t"), SortBy("s", "e", "c2")));
            // also as the smallest text of a group; the count and total are numbers
            Assert.Equal($"{Asc(0)},{Prefix(1)},{Asc(2, 3)}", PageOrder(MY, "m", tables, Table("e", "t"), Node("m", "Summarize", "Inputs", new[] { "e" },
                "GroupByColumnIndexes", new[] { 0 }, "GroupByFunctions", new[] { "1" }, "AggFunctions", new[] { "3", "1", "2" }, "AggColumnIndexes", new[] { 1, 0, 2 })));
        }

        /// <summary>
        /// Many short texts overflow the sort buffer as one long one does (seen on MySQL 8.4 with 20
        /// utf8mb4_unicode_ci columns), so only the first ten are compared; other columns all are.
        /// </summary>
        [Fact]
        public void MySqlComparesAtMostTenTextColumns()
        {
            // c0 int, c1..c25 varchar, c26 int, c27 date
            var tables = new ITableInfo[] { TableOf("t", new[] { "int" }.Concat(Enumerable.Repeat("varchar", 25)).Concat(new[] { "int", "date" }).ToArray()) };
            string Prefixes(int from, int count) => string.Join(",", Enumerable.Range(from, count).Select(Prefix));

            Assert.Equal($"{Asc(0)},{Prefixes(1, 10)},{Asc(26, 27)}", PageOrder(MY, "e", tables, Table("e", "t")));
            // the user's own text sort key is whole and isn't one of the ten
            Assert.Equal($"Column_1 DESC,{Asc(0)},{Prefixes(2, 10)},{Asc(26, 27)}", PageOrder(MY, "s", tables, Table("e", "t"), SortBy("s", "e", "c1")));
            // the ten are per ORDER BY, not per joined table
            Assert.Equal($"{Asc(0)},{Prefixes(1, 10)},{Asc(26, 27, 28, 54, 55)}",
                PageOrder(MY, "j", tables, Table("e", "t"), Table("g", "t"), Join("j", "e", "g", "Inner", "c0", "c0")));
            // the others sort by whole values, without a limit
            foreach (var d in new[] { SS, PG, SF })
            {
                Assert.Equal(Asc(Enumerable.Range(0, 28).ToArray()), PageOrder(d, "e", tables, Table("e", "t")));
            }
        }

        /// <summary>
        /// Ordering by the extracted text computes it for every row, so one row outside the page that
        /// lacks the end text fails it on SQL Server and PostgreSQL. A Summarize that groups by it has
        /// computed it already, and has no other column to tell its groups apart.
        /// </summary>
        [Fact]
        public void AnExtractedColumnIsNotATieBreaker_UnlessGroupedBy()
        {
            var tables = new ITableInfo[] { TableOf("t", "int", "varchar") };
            object[] nodes =
            {
                Table("e", "t"),
                Node("x", "Extract", "Inputs", new[] { "e" }, "InputColumnIndex", 1, "StartType", "1", "EndType", "4", "EndSearch", "@", "ResultColumnName", "Part"),
                Filter("f", "x", 0, "GreaterThan", "1"),
                Node("m", "Summarize", "Inputs", new[] { "f" }, "GroupByColumnIndexes", new[] { 2 }, "GroupByFunctions", new[] { "1" },
                    "AggFunctions", new[] { "1" }, "AggColumnIndexes", new[] { 0 }),
                Node("s", "Sort", "Inputs", new[] { "m" }, "SortColumns", new[] { "Count" }, "SortDirections", new[] { false })
            };

            foreach (var d in All)
            {
                var text = d == MY ? Prefix(1) : Asc(1);
                Assert.Equal($"{Asc(0)},{text}", PageOrder(d, "x", tables, nodes));
                Assert.Equal($"{Asc(0)},{text}", PageOrder(d, "f", tables, nodes));
                Assert.Equal("Column_1 DESC," + (d == MY ? Prefix(0) : Asc(0)), PageOrder(d, "s", tables, nodes));
            }
        }

        /// <summary>t is (int, text, varchar, datetime): text can't be sorted on SQL Server, wherever a node moves it.</summary>
        [Fact]
        public void EveryNodeKnowsWhichOfItsColumnsAreNotOrderable()
        {
            var t = TableOf("t", "int", "text", "varchar", "datetime");
            var e = Table("e", "t");

            Assert.Equal(Asc(0, 2, 3), PageOrder(SS, "f", new[] { t }, e, Filter("f", "e", 0, "GreaterThan", "1")));
            // the select renumbers: varchar, text, int; an index past the input is ignored
            Assert.Equal(Asc(0, 2), PageOrder(SS, "x", new[] { t }, e, Node("x", "Select", "Inputs", new[] { "e" }, "IncludedColumnIndexes", new[] { 2, 9, 1, 0 })));
            Assert.Equal(Asc(0, 2, 3, 4, 6, 7), PageOrder(SS, "j", new[] { t }, e, Table("g", "t"), Join("j", "e", "g", "Inner", "c0", "c0")));

            // never the extracted column (see AnExtractedColumnIsNotATieBreaker)
            Dictionary<string, object> Extract(int column) =>
                Node("x", "Extract", "Inputs", new[] { "e" }, "InputColumnIndex", column, "StartType", "1", "EndType", "1", "ResultColumnName", "Part");
            Assert.Equal(Asc(0, 2, 3), PageOrder(SS, "x", new[] { t }, e, Extract(1)));
            Assert.Equal(Asc(0, 2, 3), PageOrder(SS, "x", new[] { t }, e, Extract(3)));

            Assert.Equal(Asc(0, 2), PageOrder(SS, "p", new[] { t }, e,
                Node("p", "Pie Chart", "Inputs", new[] { "e" }, "HorizontalAxis", "c2", "DataSeriesColumnIndexes", new[] { 1, 0 })));
            // a scatter chart's colour column (here c0, then the unorderable c1) follows its series
            Assert.Equal(Asc(0, 1), PageOrder(SS, "p", new[] { t }, e,
                Node("p", "Scatter Chart", "Inputs", new[] { "e" }, "HorizontalAxis", "c2", "DataSeriesColumnIndexes", new int[0], "ColorColumnIndex", 0)));
            Assert.Equal(Asc(0, 1), PageOrder(SS, "p", new[] { t }, e,
                Node("p", "Scatter Chart", "Inputs", new[] { "e" }, "HorizontalAxis", "c2", "DataSeriesColumnIndexes", new[] { 0 }, "ColorColumnIndex", 1)));

            // grouped by c0, c1 and the year of c3; a count without a column (as the old builder saved it)
            Assert.Equal(Asc(0, 2, 3), PageOrder(SS, "m", new[] { t }, e, Node("m", "Summarize", "Inputs", new[] { "e" },
                "GroupByColumnIndexes", new[] { 0, 1, 3 }, "GroupByFunctions", new[] { "1", "1", "3" }, "AggFunctions", new[] { "1" }, "AggColumnIndexes", new int[0])));
        }

        [Fact]
        public void AnAppendedColumnIsATieBreakerOnlyWhenEveryInputCanOrderIt()
        {
            // varchar UNION ALL text is text on SQL Server
            var tables = new ITableInfo[] { TableOf("a", "int", "varchar", "varchar"), TableOf("b", "int", "text", "varchar") };
            object[] nodes =
            {
                Table("a", "a"), Table("b", "b"), Node("u", "Append", "Inputs", new[] { "a", "b" }, "IncludeUniqueColumns", true),
                Filter("f", "u", 0, "GreaterThan", "1")
            };

            Assert.Equal(Asc(0, 2), PageOrder(SS, "u", tables, nodes));
            Assert.Equal(Asc(0, 2), PageOrder(SS, "f", tables, nodes));
            Assert.Equal(Asc(0, 1, 2), PageOrder(PG, "u", tables, nodes));
        }
    }
}
