using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Every node type (Data Table, Join, Filter, Sort, Select, Summarize, Extract, Append, Box Plot) run on
    /// each selected database, with the rows worked out here from the seed.
    /// </summary>
    public partial class RealDatabaseMatrixApiTests
    {
        private static readonly string[] CustomerNames =
        {
            "Contoso B.V.", "Fabrikam Inc.", "Northwind Retail", "Litware, Inc.", "Wide World Importers", "Tailspin Traders",
            "Proseware, Inc.", "Alpine Ski Haus", "Coho Winery", "Margie's Travel", "Adventure Works", "Blue Yonder Airlines"
        };

        private static readonly (string Name, string Category, decimal Price)[] Products =
        {
            ("Trail Shoes", "Footwear", 89.00m), ("Rain Jacket", "Outerwear", 149.50m), ("Wool Socks", "Accessories", 12.00m),
            ("Day Pack", "Bags", 65.00m), ("Head Torch", "Accessories", 34.99m), ("Down Vest", "Outerwear", 119.00m),
            ("Water Bottle", "Accessories", 18.50m), ("Hiking Poles", "Equipment", 79.00m)
        };

        // ------------------------------------------------------------------ node helpers

        private static JsonObject FilterNode(string id, string input, int column, string op, string value, bool caseSensitive = false) => new JsonObject
        {
            ["Id"] = id, ["Type"] = "Filter", ["Inputs"] = new JsonArray(input),
            ["FilterColumnIndex"] = column, ["Operator"] = op, ["FilterValue1"] = value, ["CaseSensitive"] = caseSensitive
        };

        private static JsonObject SortNode(string id, string input, params (string Column, bool Ascending)[] keys) => new JsonObject
        {
            ["Id"] = id, ["Type"] = "Sort", ["Inputs"] = new JsonArray(input),
            ["SortColumns"] = new JsonArray(keys.Select(k => (JsonNode)k.Column).ToArray()),
            ["SortDirections"] = new JsonArray(keys.Select(k => (JsonNode)k.Ascending).ToArray())
        };

        private static JsonObject SelectNode(string id, string input, params (int Column, string Alias)[] columns) => new JsonObject
        {
            ["Id"] = id, ["Type"] = "Select", ["Inputs"] = new JsonArray(input),
            ["IncludedColumnIndexes"] = new JsonArray(columns.Select(c => (JsonNode)c.Column).ToArray()),
            ["ColumnAliases"] = new JsonArray(columns.Select(c => (JsonNode)c.Alias).ToArray())
        };

        /// <summary>Group by (column, function: 1 value, 2 month, 3 year), aggregates (function, column).</summary>
        private static JsonObject SummarizeNode(string id, string input, (int Column, string Function)[] groupBy, params (string Function, int Column)[] aggregates) => new JsonObject
        {
            ["Id"] = id, ["Type"] = "Summarize", ["Inputs"] = new JsonArray(input),
            ["GroupByColumnIndexes"] = new JsonArray(groupBy.Select(g => (JsonNode)g.Column).ToArray()),
            ["GroupByFunctions"] = new JsonArray(groupBy.Select(g => (JsonNode)g.Function).ToArray()),
            ["AggFunctions"] = new JsonArray(aggregates.Select(a => (JsonNode)a.Function).ToArray()),
            ["AggColumnIndexes"] = new JsonArray(aggregates.Select(a => (JsonNode)a.Column).ToArray())
        };

        private const string Count = "1", Total = "2", Minimum = "3", Maximum = "4", Median = "6";
        private const string ByValue = "1", ByMonth = "2", ByYear = "3";

        /// <summary>An Extract node; start / end types and positions as the Engine's ExtractStartTypes / ExtractEndTypes number them.</summary>
        private static JsonObject ExtractNode(string id, string input, int column, int startType, int endType,
            int startPosition = 0, string startSearch = null, int endPosition = 0, string endSearch = null) => new JsonObject
        {
            ["Id"] = id, ["Type"] = "Extract", ["Inputs"] = new JsonArray(input), ["InputColumnIndex"] = column,
            ["StartType"] = startType.ToString(CultureInfo.InvariantCulture), ["StartPosition"] = startPosition, ["StartSearch"] = startSearch,
            ["EndType"] = endType.ToString(CultureInfo.InvariantCulture), ["EndPosition"] = endPosition, ["EndSearch"] = endSearch,
            ["ResultColumnName"] = "Part"
        };

        /// <summary>The rows of node <paramref name="nodeId"/>, checking the row count query agrees with them.</summary>
        private async Task<List<JsonArray>> RowsAsync(int connectionId, JsonArray nodes, string nodeId)
        {
            var results = await PreviewAsync(connectionId, nodes, nodeId);
            var rows = results.GetValue<JsonArray>("rows").Select(r => (JsonArray)r).ToList();
            Assert.Equal(rows.Count, results.GetValue<int>("rowCount"));
            return rows;
        }

        /// <summary>
        /// The ids in the rows, sorted: unsorted results come in the order of the table's first
        /// introspected column, which is not the id on every database.
        /// </summary>
        private static int[] Ids(List<JsonArray> rows, int column) => rows.Select(r => (int)Dec(r[column])).OrderBy(i => i).ToArray();

        private static int? IntOrNull(JsonNode value) => value == null ? null : (int)Dec(value);

        private static string Text(JsonNode value) => value?.GetValue<string>();

        // ------------------------------------------------------------------ Join

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_EveryJoinType_ReturnsTheExpectedPairs(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var customers = ColumnNames(tables, "customers");
            var orders = ColumnNames(tables, "orders");
            int customerKey = Index(customers, "customer_id"), orderKey = Index(orders, "order_id");

            // US customers (2, 4, 7, 9, 11) and orders 1 to 3 (of customers 1, 2, 3): one match.
            int[] left = { 2, 4, 7, 9, 11 };
            int[] right = { 1, 2, 3 };
            var expected = new Dictionary<string, (int?, int?)[]>
            {
                ["Inner"] = new (int?, int?)[] { (2, 2) },
                ["LeftOuter"] = left.Select(c => ((int?)c, c == 2 ? (int?)2 : null)).ToArray(),
                ["RightOuter"] = right.Select(o => (o == 2 ? (int?)2 : null, (int?)o)).ToArray(),
                ["FullOuter"] = new (int?, int?)[] { (2, 2), (4, null), (7, null), (9, null), (11, null), (null, 1), (null, 3) },
                ["Cross"] = left.SelectMany(c => right.Select(o => ((int?)c, (int?)o))).ToArray(),
            };

            foreach (var (joinType, pairs) in expected)
            {
                var nodes = Nodes(
                    DataTable(tables, "cus", "customers"),
                    DataTable(tables, "ord", "orders"),
                    FilterNode("us", "cus", Index(customers, "country"), "EqualTo", "USA"),
                    FilterNode("few", "ord", orderKey, "LessThanOrEqualTo", "3"),
                    new JsonObject
                    {
                        ["Id"] = "jn", ["Type"] = "Join", ["Inputs"] = new JsonArray("us", "few"), ["JoinType"] = joinType,
                        ["Table1Column"] = customers[customerKey], ["Table2Column"] = orders[Index(orders, "customer_id")]
                    });
                var rows = await RowsAsync(id, nodes, "jn");
                Assert.Equal(pairs.OrderBy(p => p.Item1).ThenBy(p => p.Item2),
                    rows.Select(r => (IntOrNull(r[customerKey]), IntOrNull(r[customers.Count + orderKey]))).OrderBy(p => p.Item1).ThenBy(p => p.Item2));
            }
        }

        // ------------------------------------------------------------------ Filter

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_FilterValues_AreBoundNotConcatenated(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var customers = ColumnNames(tables, "customers");
            int key = Index(customers, "customer_id"), name = Index(customers, "name"), city = Index(customers, "city");

            async Task AssertCustomers(int[] expected, params (int Column, string Op, string Value)[] filters)
            {
                var nodes = Nodes(DataTable(tables, "cus", "customers"));
                string input = "cus";
                for (int i = 0; i < filters.Length; i++)
                {
                    nodes.Add(FilterNode("f" + i, input, filters[i].Column, filters[i].Op, filters[i].Value));
                    input = "f" + i;
                }
                var rows = await RowsAsync(id, nodes, input);
                Assert.Equal(expected, Ids(rows, key));
            }

            await AssertCustomers(new[] { 10 }, (name, "EqualTo", "margie's travel")); // case-insensitive, with a quote
            await AssertCustomers(new[] { 2, 4, 7 }, (name, "EndsWith", "Inc."));
            await AssertCustomers(new[] { 7 }, (city, "StartsWith", "san"), (name, "Contains", ", inc"));
            await AssertCustomers(Array.Empty<int>(), (name, "EqualTo", "x' OR 1=1 --"));
            await AssertCustomers(Array.Empty<int>(), (name, "Contains", ":2) OR 1=1 --"));

            // Ten or more values: Snowflake's :1 isn't the start of :10, and each filter gets its own.
            var chain = CustomerNames.Where(n => n != "Coho Winery").Select(n => (name, "DoesNotContain", n));
            await AssertCustomers(new[] { 9 }, chain.ToArray());
        }

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_FilterOnADateAndAnotherColumn_ReturnsTheExpectedOrders(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var orders = ColumnNames(tables, "orders");
            int key = Index(orders, "order_id");

            // The date is bound as text: the database converts it.
            var nodes = Nodes(
                DataTable(tables, "ord", "orders"),
                FilterNode("from", "ord", Index(orders, "order_date"), "GreaterThanOrEqualTo", "2025-06-01"),
                FilterNode("to", "from", Index(orders, "order_date"), "LessThan", "2025-07-01"),
                FilterNode("st", "to", Index(orders, "status"), "DoesNotEqual", "Cancelled"));
            var rows = await RowsAsync(id, nodes, "st");
            Assert.Equal(Orders.Where(o => o.Date.Month == 6 && o.Status != "Cancelled").Select(o => o.Id), Ids(rows, key));

            // Compared with another column of the row: orders whose id is their customer's.
            var same = FilterNode("same", "ord", key, "EqualTo", null);
            same["FilterCompareColumnIndex"] = Index(orders, "customer_id");
            rows = await RowsAsync(id, Nodes(DataTable(tables, "ord", "orders"), same), "same");
            Assert.Equal(Enumerable.Range(1, 12), Ids(rows, key));
        }

        // ------------------------------------------------------------------ Sort and Select

        /// <summary>
        /// The final query selects <c>Column_n AS "name"</c> and orders by <c>Column_n</c>, which is
        /// not a column of its result: the database must resolve it in the FROM clause. A Select
        /// that leaves the sorted column out still returns the rows in the Sort's order (docs/advanced.md).
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_SortThenSelect_OrdersByColumnsTheResultRenames(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var products = ColumnNames(tables, "products");
            int name = Index(products, "name"), category = Index(products, "category"), price = Index(products, "unit_price");
            var sorted = new[]
            {
                DataTable(tables, "pro", "products"),
                SortNode("srt", "pro", (products[category], false), (products[price], true))
            };

            JsonArray Then(JsonObject node) => Nodes(sorted.Select(n => (JsonObject)n.DeepClone()).Append(node).ToArray());

            var byCategory = Products.OrderByDescending(p => p.Category, StringComparer.Ordinal).ThenBy(p => p.Price).ToList();
            var rows = await RowsAsync(id, Nodes(sorted.Select(n => (JsonObject)n.DeepClone()).ToArray()), "srt");
            Assert.Equal(byCategory.Select(p => p.Name), rows.Select(r => Text(r[name])));

            // both sort columns kept, in another position and under other names
            var select = Then(SelectNode("sel", "srt", (name, "Product"), (price, "Unit price"), (category, null)));
            var results = await PreviewAsync(id, select, "sel");
            AssertHeaders(type, results, "Product", "Unit price", "category");
            Assert.Equal(byCategory.Select(p => (p.Name, p.Price, p.Category)),
                results.GetValue<JsonArray>("rows").Select(r => (Text(r[0]), Dec(r[1]), Text(r[2]))));

            // the leading sort column isn't selected: still in the Sort's order, and not in the result
            rows = await RowsAsync(id, Then(SelectNode("sel", "srt", (name, null), (price, null))), "sel");
            Assert.Equal(byCategory.Select(p => p.Name), rows.Select(r => Text(r[0])));
            Assert.All(rows, r => Assert.Equal(2, r.AsArray().Count));

            // ... and through later nodes, a second Select dropping the other sort column too
            var chain = Then(SelectNode("sel", "srt", (name, null), (price, null)));
            chain.Add(FilterNode("flt", "sel", 1, "GreaterThan", "15"));
            chain.Add(SelectNode("last", "flt", (0, null)));
            rows = await RowsAsync(id, chain, "last");
            Assert.Equal(byCategory.Where(p => p.Price > 15m).Select(p => p.Name), rows.Select(r => Text(r[0])));
        }

        /// <summary>
        /// 480 order items, sorted on a quantity that has only 4 values, read as 20 pages: each row
        /// must be on exactly one of them. Tied rows used to come in another order on each page.
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_PagesOfASortWithTies_ReturnEveryRowExactlyOnce(string type, string transport)
        {
            const int pages = 20, pageSize = 24;
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var items = ColumnNames(tables, "order_items");
            int key = Index(items, "order_item_id"), order = Index(items, "order_id"), product = Index(items, "product_id"), quantity = Index(items, "quantity");
            var sorted = new[] { DataTable(tables, "itm", "order_items"), SortNode("srt", "itm", (items[quantity], false)) };

            async Task<List<JsonArray>> ReadPages(string nodeId, params JsonObject[] nodes)
            {
                var rows = new List<JsonArray>();
                for (int page = 0; page < pages; page++)
                {
                    var result = await PreviewAsync(id, Nodes(nodes.Select(n => (JsonObject)n.DeepClone()).ToArray()), nodeId, page * pageSize, pageSize);
                    Assert.Equal(pages * pageSize, result.GetValue<int>("rowCount"));
                    var pageRows = result.GetValue<JsonArray>("rows").Select(r => (JsonArray)r).ToList();
                    Assert.Equal(pageSize, pageRows.Count);
                    rows.AddRange(pageRows);
                }
                return rows;
            }

            var all = await ReadPages("srt", sorted);
            Assert.Equal(Enumerable.Range(1, pages * pageSize), Ids(all, key));
            var quantities = all.Select(r => (int)Dec(r[quantity])).ToList();
            Assert.Equal(quantities.OrderByDescending(q => q), quantities);

            // Without the key or the sort column in the result: (order, product) still tells rows apart.
            var selected = await ReadPages("sel", sorted.Append(SelectNode("sel", "srt", (order, null), (product, null))).ToArray());
            Assert.Equal(
                Enumerable.Range(1, 240).SelectMany(o => new[] { (o, (o % 8) + 1), (o, ((o + 1) % 8) + 1) }).OrderBy(p => p),
                selected.Select(r => ((int)Dec(r[0]), (int)Dec(r[1]))).OrderBy(p => p));
        }

        /// <summary>
        /// The first customer's name up to ".": Northwind Retail (3) has none, which must not matter to
        /// a page it isn't on (SUBSTRING refuses its negative length on SQL Server and PostgreSQL). Not
        /// tested with it right after the page: PostgreSQL reads one row further, to see the page end.
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_PageOfAnExtract_IgnoresRowsOnOtherPagesWithoutTheEndText(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var customers = ColumnNames(tables, "customers");
            int key = Index(customers, "customer_id"), name = Index(customers, "name");

            var result = await PreviewAsync(id, Nodes(
                DataTable(tables, "cus", "customers"),
                SortNode("srt", "cus", (customers[key], true)),
                ExtractNode("ext", "srt", name, 1, 4, endSearch: ".")), "ext", 0, 1);

            var row = (JsonArray)Assert.Single(result.GetValue<JsonArray>("rows"));
            Assert.Equal("Contoso B", Text(row[customers.Count]));
        }

        /// <summary>
        /// 1,000 rows of 40 utf8mb4_unicode_ci texts, sorted on one of them: ordering by all of them
        /// fails with "Out of sort memory" (1038) with MySQL's default sort buffer
        /// (not steadily: some counts between 20 and 35 fit again, so keep it at 40).
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_PagesOfAMySqlTableWithManyTextColumns_FitTheSortBuffer(string type, string transport)
        {
            if (type != "mysql" || transport != Direct) return; // MySQL's own limit; the table is made over a direct connection

            const int texts = 40, rowCount = 1000, pageSize = 100;
            string table = "wide_" + Guid.NewGuid().ToString("N")[..8];
            string Columns(Func<int, string> column) => string.Join(", ", Enumerable.Range(0, texts).Select(column));

            var body = ConnectionBody(type);
            await using var db = new MySqlConnector.MySqlConnection(new MySqlConnector.MySqlConnectionStringBuilder
            {
                Server = body.GetValue<string>("server"), Port = (uint)body.GetValue<int>("port"), Database = body.GetValue<string>("databaseName"),
                UserID = body.GetValue<string>("username"), Password = body.GetValue<string>("password")
            }.ConnectionString);
            await db.OpenAsync();
            async Task Execute(string sql)
            {
                await using var command = new MySqlConnector.MySqlCommand(sql, db);
                await command.ExecuteNonQueryAsync();
            }

            try
            {
                await Execute($"CREATE TABLE {table} (id INT PRIMARY KEY, {Columns(i => $"t{i} VARCHAR(255) NOT NULL")}) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
                await Execute($"INSERT INTO {table} WITH RECURSIVE seq (g) AS (SELECT 1 UNION ALL SELECT g + 1 FROM seq WHERE g < {rowCount}) "
                    + $"SELECT g, {Columns(i => $"REPEAT(CHAR(97 + (g + {i}) % 4), 100)")} FROM seq");

                await PrepareAsync(transport);
                int id = await CreateConnectionAsync(type, transport);
                var tables = await TablesAsync(id);
                int key = Index(ColumnNames(tables, table), "id");
                var nodes = Nodes(DataTable(tables, "wid", table), SortNode("srt", "wid", ("t0", false)));

                var rows = new List<JsonArray>();
                for (int start = 0; start < rowCount; start += pageSize)
                {
                    var result = await PreviewAsync(id, nodes, "srt", start, pageSize);
                    rows.AddRange(result.GetValue<JsonArray>("rows").Select(r => (JsonArray)r));
                }
                Assert.Equal(Enumerable.Range(1, rowCount), Ids(rows, key));
            }
            finally
            {
                await Execute($"DROP TABLE IF EXISTS {table}");
            }
        }

        /// <summary>
        /// MySQL's own types, in a preview and in the Excel file (the one scheduled emails attach): one odd
        /// value (a date that isn't one, a CHAR(36) that isn't a GUID) must not fail the report.
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_AndExport_OfMySqlTypes(string type, string transport)
        {
            if (type != "mysql" || transport != Direct) return; // the table is made over a direct connection

            string table = "types_" + Guid.NewGuid().ToString("N")[..8];
            var body = ConnectionBody(type);
            await using var db = new MySqlConnector.MySqlConnection(new MySqlConnector.MySqlConnectionStringBuilder
            {
                Server = body.GetValue<string>("server"), Port = (uint)body.GetValue<int>("port"), Database = body.GetValue<string>("databaseName"),
                UserID = body.GetValue<string>("username"), Password = body.GetValue<string>("password")
            }.ConnectionString);
            await db.OpenAsync();
            async Task Execute(string sql)
            {
                await using var command = new MySqlConnector.MySqlCommand(sql, db);
                await command.ExecuteNonQueryAsync();
            }

            try
            {
                await Execute("SET SESSION sql_mode = ''"); // let zero dates in
                await Execute($"CREATE TABLE {table} (id INT PRIMARY KEY, flag TINYINT(1), big BIGINT UNSIGNED, amount DECIMAL(30,10), bits BIT(8), "
                    + "day DATE, moment DATETIME(6), stamp TIMESTAMP NULL, clock TIME, yr YEAR, guid CHAR(36), note VARCHAR(20))");
                await Execute($"INSERT INTO {table} VALUES "
                    + "(1, 1, 18446744073709551615, 1234567890.5, 5, '2024-02-03', '2024-02-03 04:05:06.123456', '2024-02-03 04:05:06', '13:14:15', 2024, "
                    + "'6F9619FF-8B86-D011-B42D-00C04FC964FF', CONCAT('a', CHAR(92), 'b')), "
                    + "(2, 0, 0, 0, 0, '0000-00-00', '2024-05-00', NULL, '200:00:00', 0, 'not a guid', 'x'), "
                    + "(3, NULL, NULL, NULL, NULL, '2024-00-00', NULL, NULL, NULL, NULL, '', NULL)");

                await PrepareAsync(transport);
                int id = await CreateConnectionAsync(type, transport);
                var tables = await TablesAsync(id);
                var columns = ColumnNames(tables, table);
                var nodes = Nodes(DataTable(tables, "typ", table), SortNode("srt", "typ", ("id", true)),
                    FilterNode("bsl", "typ", Index(columns, "note"), "EqualTo", "a\\b", caseSensitive: true));

                var result = await PreviewAsync(id, nodes, "srt");
                var rows = result.GetValue<JsonArray>("rows").Select(r => (JsonArray)r).ToList();
                Assert.Equal(3, rows.Count);
                string Json(int row, string column) => rows[row][Index(columns, column)]?.ToJsonString() ?? "null";
                string[] Row(int row) => new[] { "flag", "big", "amount", "bits", "day", "moment", "stamp", "clock", "yr", "guid" }.Select(c => Json(row, c)).ToArray();
                const string NoDate = "\"0001-01-01T00:00:00\"";
                Assert.Equal(new[] { "true", "18446744073709551615", "1234567890.5000000000", "5", "\"2024-02-03T00:00:00\"",
                    "\"2024-02-03T04:05:06.123456\"", "\"2024-02-03T04:05:06\"", "\"13:14:15\"", "2024", "\"6F9619FF-8B86-D011-B42D-00C04FC964FF\"" }, Row(0));
                Assert.Equal(new[] { "false", "0", "0.0000000000", "0", NoDate, NoDate, "null", "\"8.08:00:00\"", "0", "\"not a guid\"" }, Row(1));
                Assert.Equal(new[] { "null", "null", "null", "null", NoDate, "null", "null", "null", "null", "\"\"" }, Row(2));

                var types = result.GetValue<JsonArray>("columnTypes").Select(Text).ToList();
                Assert.Equal(new[] { "TINYINT", "DATE", "TIMESTAMP", "YEAR", "CHAR" },
                    new[] { "flag", "day", "stamp", "yr", "guid" }.Select(c => types[Index(columns, c)]).ToArray());

                // The bound value reaches the server whole, whatever its sql_mode says about backslashes.
                Assert.Equal(new[] { 1 }, Ids(await RowsAsync(id, nodes, "bsl"), Index(columns, "id")));

                using var create = await Send(HttpMethod.Post, "/api/v1/queries", new JsonObject
                {
                    ["name"] = "Types", ["connectionId"] = id, ["queryDefinition"] = new JsonObject { ["Nodes"] = nodes.DeepClone(), ["SelectedNodeId"] = "srt" }.ToJsonString()
                });
                int queryId = (await Ok(create, HttpStatusCode.Created)).GetValue<int>("id");
                using var export = await _client.GetAsync($"/api/v1/queries/{queryId}/export");
                Assert.Equal(HttpStatusCode.OK, export.StatusCode);
                using var workbook = SpreadsheetDocument.Open(await export.Content.ReadAsStreamAsync(), false);
                var cells = workbook.WorkbookPart.WorksheetParts.Single().Worksheet.Descendants<Row>().ElementAt(1).Elements<Cell>().ToList();
                foreach (var (column, value) in new[] { ("flag", "1"), ("bits", "5"), ("yr", "2024") })
                    Assert.Equal(value, cells[Index(columns, column)].CellValue.Text);
                // Excel's serial numbers: dates are date cells, not text
                double Serial(string column) => double.Parse(cells[Index(columns, column)].CellValue.Text, CultureInfo.InvariantCulture);
                Assert.Equal(new DateTime(2024, 2, 3).ToOADate(), Serial("day"));
                Assert.Equal(new DateTime(2024, 2, 3, 4, 5, 6).ToOADate(), Serial("stamp"), 8);
                Assert.Equal(new TimeSpan(13, 14, 15).TotalDays, Serial("clock"), 8);
            }
            finally
            {
                await Execute($"DROP TABLE IF EXISTS {table}");
            }
        }

        // ------------------------------------------------------------------ Summarize

        /// <summary>
        /// Summarize writes <c>SELECT Column_3 AS Column_0, MIN(Column_0) AS Column_1 ... GROUP BY Column_3</c>:
        /// the same names are both input columns and output aliases. The answer is only right if the
        /// database reads <c>Column_n</c> in an aggregate and in GROUP BY as the input column, not as
        /// an earlier (lateral) alias of the select list.
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_SummarizeWhoseAliasesReuseInputColumnNames_ReadsTheInputColumns(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var orders = ColumnNames(tables, "orders");
            int key = Index(orders, "order_id"), customer = Index(orders, "customer_id"), date = Index(orders, "order_date"),
                status = Index(orders, "status"), amount = Index(orders, "total_amount");

            // In the seed's declared order (which Snowflake keeps): order_id = Column_0, the alias of the group column; customer_id = Column_1, the alias of MIN.
            var nodes = Nodes(DataTable(tables, "ord", "orders"),
                SummarizeNode("sum", "ord", new[] { (status, ByValue) }, (Minimum, key), (Maximum, customer), (Total, customer), (Total, amount)));
            var rows = await RowsAsync(id, nodes, "sum");
            Assert.Equal(
                Orders.GroupBy(o => o.Status).OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => (g.Key, (decimal)g.Min(o => o.Id), (decimal)g.Max(o => o.CustomerId), (decimal)g.Sum(o => o.CustomerId), g.Sum(o => o.Amount))),
                rows.Select(r => (Text(r[0]), Dec(r[1]), Dec(r[2]), Dec(r[3]), Dec(r[4]))));

            // Month(order_date) = Month(Column_2) is grouped on while Column_2 is also the alias of SUM,
            // and customer_id = Column_1 keeps its name but order_id = Column_0 is now the month.
            nodes = Nodes(DataTable(tables, "ord", "orders"),
                SummarizeNode("sum", "ord", new[] { (date, ByMonth), (customer, ByValue) }, (Total, key), (Count, key)));
            rows = await RowsAsync(id, nodes, "sum");
            Assert.Equal(
                Orders.GroupBy(o => (o.Date.Month, o.CustomerId)).OrderBy(g => g.Key)
                    .Select(g => (g.Key.Month, g.Key.CustomerId, g.Sum(o => o.Id), g.Count())),
                rows.Select(r => ((int)Dec(r[0]), (int)Dec(r[1]), (int)Dec(r[2]), (int)Dec(r[3]))).OrderBy(r => (r.Item1, r.Item2)));
        }

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_SummarizeByYearAndMonth_ReturnsTheExpectedRows(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var orders = ColumnNames(tables, "orders");
            int date = Index(orders, "order_date"), amount = Index(orders, "total_amount");

            var nodes = Nodes(DataTable(tables, "ord", "orders"),
                SummarizeNode("sum", "ord", new[] { (date, ByYear), (date, ByMonth) }, (Count, amount), (Minimum, amount), (Maximum, amount), (Total, amount)));
            var results = await PreviewAsync(id, nodes, "sum");

            AssertHeaders(type, results, "order_date Year", "order_date Month", "Count", "Minimum total_amount", "Maximum total_amount", "Total total_amount");
            Assert.Equal(
                Orders.GroupBy(o => (o.Date.Year, o.Date.Month)).OrderBy(g => g.Key)
                    .Select(g => (g.Key.Year, g.Key.Month, g.Count(), g.Min(o => o.Amount), g.Max(o => o.Amount), g.Sum(o => o.Amount))),
                results.GetValue<JsonArray>("rows")
                    .Select(r => ((int)Dec(r[0]), (int)Dec(r[1]), (int)Dec(r[2]), Dec(r[3]), Dec(r[4]), Dec(r[5]))).OrderBy(r => (r.Item1, r.Item2)));
        }

        // ------------------------------------------------------------------ Extract

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_Extract_FromTextNumbersAndDates(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var orders = ColumnNames(tables, "orders");
            int key = Index(orders, "order_id"), status = Index(orders, "status"), date = Index(orders, "order_date");

            // Shipped orders, so every search below finds its text ("Shipped").
            async Task AssertParts(string what, Func<SeedOrder, string> expected, JsonObject extract)
            {
                var nodes = Nodes(DataTable(tables, "ord", "orders"), FilterNode("flt", "ord", status, "EqualTo", "Shipped"), extract);
                var rows = await RowsAsync(id, nodes, "ext");
                var actual = rows.OrderBy(r => Dec(r[key])).Select(r => $"{Dec(r[key]):0} {Text(r[orders.Count])}").ToList();
                var wanted = Orders.Where(o => o.Status == "Shipped").Select(o => $"{o.Id} {expected(o)}").ToList();
                Assert.True(wanted.SequenceEqual(actual), $"{what}: expected [{string.Join(", ", wanted.Take(5))}, ...], got [{string.Join(", ", actual.Take(5))}, ...]");
            }

            // text: every way to start and to end
            await AssertParts("whole text", _ => "Shipped", ExtractNode("ext", "flt", status, 1, 1));
            await AssertParts("position to the end", _ => "ipped", ExtractNode("ext", "flt", status, 2, 1, startPosition: 3));
            await AssertParts("length", _ => "Ship", ExtractNode("ext", "flt", status, 1, 3, endPosition: 4));
            await AssertParts("on a match to the end", _ => "ipped", ExtractNode("ext", "flt", status, 3, 1, startSearch: "ip"));
            await AssertParts("after a match to the end", _ => "ped", ExtractNode("ext", "flt", status, 4, 1, startSearch: "ip"));
            await AssertParts("after a match, on the next", _ => "pp", ExtractNode("ext", "flt", status, 4, 4, startSearch: "hi", endSearch: "ed"));
            await AssertParts("on a match, after the next", _ => "hipped", ExtractNode("ext", "flt", status, 3, 5, startSearch: "h", endSearch: "ed"));

            // dates and numbers are converted to text first
            await AssertParts("year of a date", o => o.Date.ToString("yyyy", CultureInfo.InvariantCulture), ExtractNode("ext", "flt", date, 1, 3, endPosition: 4));
            await AssertParts("month of a date", o => o.Date.ToString("MM", CultureInfo.InvariantCulture), ExtractNode("ext", "flt", date, 4, 4, startSearch: "-", endSearch: "-"));
            await AssertParts("first digit of a number", o => o.Id.ToString(CultureInfo.InvariantCulture)[..1], ExtractNode("ext", "flt", key, 1, 3, endPosition: 1));

            // The extracted column can be used downstream: orders per month text.
            var summary = Nodes(DataTable(tables, "ord", "orders"),
                ExtractNode("ext", "ord", date, 1, 3, endPosition: 7),
                SummarizeNode("sum", "ext", new[] { (orders.Count, ByValue) }, (Count, key)));
            var months = await RowsAsync(id, summary, "sum");
            Assert.Equal(Orders.GroupBy(o => o.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture)).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.Count())),
                months.Select(r => (Text(r[0]), (int)Dec(r[1]))));
        }

        // ------------------------------------------------------------------ Append

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_Append_CommonAndAllColumns(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var customers = ColumnNames(tables, "customers");
            var products = ColumnNames(tables, "products");

            JsonArray Append(bool all) => Nodes(DataTable(tables, "cus", "customers"), DataTable(tables, "pro", "products"),
                new JsonObject { ["Id"] = "app", ["Type"] = "Append", ["Inputs"] = new JsonArray("cus", "pro"), ["IncludeUniqueColumns"] = all });

            // Only "name" is in both.
            var common = await PreviewAsync(id, Append(all: false), "app");
            AssertHeaders(type, common, "name");
            Assert.Equal(20, common.GetValue<int>("rowCount"));
            Assert.Equal(CustomerNames.Concat(Products.Select(p => p.Name)).OrderBy(n => n, StringComparer.Ordinal),
                common.GetValue<JsonArray>("rows").Select(r => Text(r[0])).OrderBy(n => n, StringComparer.Ordinal));

            // Every column of both, with NULL where a table has none.
            var columns = customers.Union(products).ToList();
            var every = await PreviewAsync(id, Append(all: true), "app");
            AssertHeaders(type, every, columns.ToArray());
            int name = Index(columns, "name"), country = Index(columns, "country"), price = Index(columns, "unit_price");
            Assert.Equal(
                CustomerNames.Select((n, i) => (n, CustomerCountries[i], (decimal?)null)).Concat(Products.Select(p => (p.Name, (string)null, (decimal?)p.Price)))
                    .OrderBy(r => r.Item1, StringComparer.Ordinal),
                every.GetValue<JsonArray>("rows").Select(r => (Text(r[name]), Text(r[country]), r[price] == null ? null : (decimal?)Dec(r[price])))
                    .OrderBy(r => r.Item1, StringComparer.Ordinal));
        }

        // ------------------------------------------------------------------ Box Plot

        private static JsonObject BoxPlotNode(string id, string input, string axis, int value) => new JsonObject
        {
            ["Id"] = id, ["Type"] = "Box Plot", ["Inputs"] = new JsonArray(input),
            ["HorizontalAxis"] = axis, ["DataSeriesColumnIndexes"] = new JsonArray(value)
        };

        /// <summary>One box: the group, then minimum, lower quartile, median, upper quartile and maximum (null: a group without values).</summary>
        private sealed record Box(string Group, decimal? Minimum, decimal? Lower, decimal? Middle, decimal? Upper, decimal? Maximum)
        {
            /// <summary>From the seed's values, interpolating linearly as PERCENTILE_CONT is defined to.</summary>
            public static Box Of(string group, IEnumerable<decimal?> values)
            {
                var sorted = values.Where(v => v != null).Select(v => v.Value).OrderBy(v => v).ToArray();
                decimal? At(int quarter)
                {
                    if (sorted.Length == 0) return null;
                    decimal position = quarter * (sorted.Length - 1) / 4m;
                    int below = (int)Math.Floor(position);
                    return below == position ? sorted[below] : sorted[below] + (sorted[below + 1] - sorted[below]) * (position - below);
                }
                return new Box(group, At(0), At(1), At(2), At(3), At(4));
            }

            /// <summary>From a result row. Doubles are rounded: the exact answers have at most four decimals.</summary>
            public static Box Of(JsonArray row)
            {
                decimal? Cell(int i) => row[i] == null ? null : Math.Round(Dec(row[i]), 6);
                return new Box(Text(row[0]), Cell(1), Cell(2), Cell(3), Cell(4), Cell(5));
            }
        }

        /// <summary>
        /// Every target must give the same boxes: the ones worked out here from the seed. Each dialect
        /// has its own SQL for the quartiles (decision how-a-box-plot-computes-its-quartiles-over-the-full-result),
        /// so this is what keeps them from drifting apart. Minimum, middle line and maximum must also be what
        /// Summarize gives, without rounding.
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_BoxPlot_ReturnsTheSameQuartilesOnEveryDatabase(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var customers = ColumnNames(tables, "customers");
            var orders = ColumnNames(tables, "orders");
            var items = ColumnNames(tables, "order_items");
            int status = Index(orders, "status"), amount = Index(orders, "total_amount"), key = Index(orders, "order_id");

            async Task AssertBoxes(IEnumerable<Box> expected, JsonArray input, string source, string axis, int axisIndex, int value)
            {
                JsonArray With(JsonObject node) => Nodes(input.Select(n => (JsonObject)n.DeepClone()).Append(node).ToArray());

                var boxes = await RowsAsync(id, With(BoxPlotNode("box", source, axis, value)), "box");
                Assert.Equal(expected.OrderBy(b => b.Group, StringComparer.Ordinal), boxes.Select(Box.Of).OrderBy(b => b.Group, StringComparer.Ordinal));

                var summary = await RowsAsync(id, With(SummarizeNode("sum", source, new[] { (axisIndex, ByValue) }, (Minimum, value), (Median, value), (Maximum, value))), "sum");
                static decimal? Cell(JsonNode v) => v == null ? null : Dec(v);
                Assert.Equal(
                    summary.Select(r => (Text(r[0]), Cell(r[1]), Cell(r[2]), Cell(r[3]))).OrderBy(r => r.Item1, StringComparer.Ordinal),
                    boxes.Select(r => (Text(r[0]), Cell(r[1]), Cell(r[3]), Cell(r[5]))).OrderBy(r => r.Item1, StringComparer.Ordinal));
            }

            // Decimals: the order amounts per status, in groups of different sizes, and their headers.
            var plain = Nodes(DataTable(tables, "ord", "orders"));
            await AssertBoxes(Orders.GroupBy(o => o.Status).Select(g => Box.Of(g.Key, g.Select(o => (decimal?)o.Amount))),
                plain, "ord", "status", status, amount);
            var results = await PreviewAsync(id, Nodes(DataTable(tables, "ord", "orders"), BoxPlotNode("box", "ord", "status", amount)), "box");
            _output.WriteLine(results.ToJsonString());
            AssertHeaders(type, results, "status", "Minimum total_amount", "Lower quartile total_amount", "Median total_amount", "Upper quartile total_amount", "Maximum total_amount");

            // Every remainder of a quarter of the way: the first 1 to 9 orders, on integers.
            for (int n = 1; n <= 9; n++)
            {
                var few = Nodes(DataTable(tables, "cus", "customers"), DataTable(tables, "ord", "orders"),
                    FilterNode("flt", "ord", key, "LessThanOrEqualTo", n.ToString(CultureInfo.InvariantCulture)),
                    new JsonObject
                    {
                        ["Id"] = "jn", ["Type"] = "Join", ["Inputs"] = new JsonArray("cus", "flt"), ["JoinType"] = "LeftOuter",
                        ["Table1Column"] = customers[Index(customers, "customer_id")], ["Table2Column"] = orders[Index(orders, "customer_id")]
                    });

                // Customers without one of these orders have NULLs: beside values in their country, or
                // as the only row of their group (by name), whose box is empty.
                foreach (var (axis, label) in new (string, Func<int, string>)[] { ("country", c => CustomerCountries[c]), ("name", c => CustomerNames[c]) })
                {
                    await AssertBoxes(
                        Enumerable.Range(0, 12).GroupBy(label).Select(g => Box.Of(g.Key, g.SelectMany(c =>
                            Orders.Where(o => o.Id <= n && o.CustomerId == c + 1).Select(o => (decimal?)o.Id).DefaultIfEmpty(null)))),
                        few, "jn", axis, Index(customers, axis), customers.Count + key);
                }

                // ... and in one group of n (all joined to the same customer)
                var one = Nodes(DataTable(tables, "cus", "customers"), DataTable(tables, "ord", "orders"),
                    FilterNode("flt", "ord", key, "LessThanOrEqualTo", n.ToString(CultureInfo.InvariantCulture)),
                    FilterNode("who", "cus", Index(customers, "customer_id"), "EqualTo", "1"),
                    new JsonObject { ["Id"] = "jn", ["Type"] = "Join", ["Inputs"] = new JsonArray("who", "flt"), ["JoinType"] = "Cross" });
                await AssertBoxes(new[] { Box.Of(CustomerNames[0], Orders.Where(o => o.Id <= n).Select(o => (decimal?)o.Amount)) },
                    one, "jn", "name", Index(customers, "name"), customers.Count + amount);
            }

            // 5,760 rows, more than any page loads: quantity ((order_id + k) % 4 + 1, k in {0, 1}) per customer.
            var many = Nodes(DataTable(tables, "cus", "customers"), DataTable(tables, "itm", "order_items"),
                new JsonObject { ["Id"] = "jn", ["Type"] = "Join", ["Inputs"] = new JsonArray("cus", "itm"), ["JoinType"] = "Cross" });
            var quantities = Enumerable.Range(1, 240).SelectMany(o => new decimal?[] { (o % 4) + 1, ((o + 1) % 4) + 1 }).ToList();
            await AssertBoxes(CustomerCountries.Select((c, i) => (c, i)).GroupBy(c => c.c).Select(g => Box.Of(g.Key, g.SelectMany(_ => quantities))),
                many, "jn", "country", Index(customers, "country"), customers.Count + Index(items, "quantity"));
        }
    }
}
