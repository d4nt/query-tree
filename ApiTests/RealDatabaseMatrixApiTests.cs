using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// The real-database matrix: through the real <c>/api/v1</c> API, test the connection,
    /// introspect the tables (with foreign keys) and run join + filter + summarise reports on
    /// SQL Server, PostgreSQL and MySQL, each loaded with the sample sales schema from
    /// <c>docker/seed/</c>. Expected rows are computed here from the seed's formulas, not
    /// read back from a database.
    ///
    /// Skipped unless <c>QUERYTREE_LIVE_DB_TESTS</c> is set (<c>1</c> / <c>all</c>, or a comma
    /// list such as <c>mysql,postgresql</c>), so a plain <c>dotnet test</c> stays self-contained.
    /// Run all three with <c>docker/live-db-tests.sh</c> (see docs/dev.md).
    /// </summary>
    [Trait("Category", "LiveDatabase")]
    public class RealDatabaseMatrixApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private readonly ITestOutputHelper _output;
        private string _token;

        public RealDatabaseMatrixApiTests(ITestOutputHelper output)
        {
            _output = output;
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        // ------------------------------------------------------------------ targets

        private static readonly string[] AllDatabases = { "sqlserver", "postgresql", "mysql" };

        /// <summary>Every database, or only those listed in <c>QUERYTREE_LIVE_DB_TESTS</c> (e.g. <c>mysql,postgresql</c>).</summary>
        public static IEnumerable<object[]> Databases()
        {
            var setting = Env(LiveDatabaseTheoryAttribute.Variable, "all").Trim().ToLowerInvariant();
            var selected = setting is "1" or "true" or "all"
                ? AllDatabases
                : AllDatabases.Where(d => setting.Split(',').Select(s => s.Trim()).Contains(d)).ToArray();
            return selected.Select(t => new object[] { t });
        }

        /// <summary>The docker-compose.yml services; host and ports can be overridden by environment variables.</summary>
        private static JsonObject ConnectionBody(string type, string password = null)
        {
            string host = Env("QUERYTREE_LIVE_DB_HOST", "localhost");
            var (port, user, defaultPassword) = type switch
            {
                "sqlserver" => (int.Parse(Env("QUERYTREE_LIVE_MSSQL_PORT", "1433"), CultureInfo.InvariantCulture), "sa", "QueryTree!dev"),
                "postgresql" => (int.Parse(Env("QUERYTREE_LIVE_POSTGRES_PORT", "5432"), CultureInfo.InvariantCulture), "querytree", "querytree"),
                "mysql" => (int.Parse(Env("QUERYTREE_LIVE_MYSQL_PORT", "3306"), CultureInfo.InvariantCulture), "querytree", "querytree"),
                _ => throw new ArgumentOutOfRangeException(nameof(type))
            };
            return new JsonObject
            {
                ["name"] = "Live " + type,
                ["type"] = type,
                ["server"] = host,
                ["port"] = port,
                ["username"] = user,
                ["password"] = password ?? defaultPassword,
                ["databaseName"] = "querytree",
                ["useSsh"] = false
            };
        }

        private static string Env(string name, string fallback) =>
            Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;

        // ------------------------------------------------------------------ the expected data (docker/seed/*)

        private static readonly string[] CustomerCountries =
        {
            "Netherlands", "USA", "Germany", "USA", "UK", "New Zealand",
            "USA", "Austria", "USA", "Australia", "USA", "France"
        };

        private sealed record SeedOrder(int Id, int CustomerId, DateTime Date, string Status, decimal Amount);

        private static readonly SeedOrder[] Orders = Enumerable.Range(1, 240).Select(g => new SeedOrder(
            g,
            ((g - 1) % 12) + 1,
            new DateTime(2025, 1, 1).AddDays((g * 37) % 334),
            g % 11 == 0 ? "Cancelled" : g % 5 == 0 ? "Pending" : "Shipped",
            40 + (g * 53) % 460 + (g % 7) * 0.25m)).ToArray();

        // ------------------------------------------------------------------ helpers

        private async Task SignInAsync()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, $"live-{Guid.NewGuid():N}@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);
        }

        private Task<HttpResponseMessage> Send(HttpMethod method, string url, JsonNode body) =>
            _client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) }, _token));

        private static async Task<JsonNode> Ok(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"expected {(int)expected}, got {(int)response.StatusCode}: {text}");
            return JsonNode.Parse(text);
        }

        private async Task<int> CreateConnectionAsync(string type)
        {
            using var create = await Send(HttpMethod.Post, "/api/v1/connections", ConnectionBody(type));
            return (await Ok(create, HttpStatusCode.Created)).GetValue<int>("id");
        }

        private async Task<JsonArray> TablesAsync(int connectionId)
        {
            using var response = await _client.GetAsync($"/api/v1/connections/{connectionId}/tables");
            return (JsonArray)await Ok(response);
        }

        private static JsonObject Table(JsonArray tables, string name) =>
            (JsonObject)tables.SingleOrDefault(t => t.GetValue<string>("name") == name)
            ?? throw new Xunit.Sdk.XunitException($"table {name} not introspected; got {tables.ToJsonString()}");

        private static List<string> ColumnNames(JsonArray tables, string table) =>
            Table(tables, table).GetValue<JsonArray>("columns").Select(c => c.GetValue<string>("name")).ToList();

        private static int Index(List<string> columns, string name)
        {
            int i = columns.IndexOf(name);
            Assert.True(i >= 0, $"column {name} not in [{string.Join(", ", columns)}]");
            return i;
        }

        private static JsonArray Nodes(params JsonObject[] nodes) => new JsonArray(nodes.Select(n => (JsonNode)n).ToArray());

        private static decimal Dec(JsonNode value) => value.GetValueKind() switch
        {
            JsonValueKind.Number => value.GetValue<decimal>(),
            JsonValueKind.String => decimal.Parse(value.GetValue<string>(), CultureInfo.InvariantCulture),
            var kind => throw new Xunit.Sdk.XunitException($"not a number: {kind} {value.ToJsonString()}")
        };

        /// <summary>Orders joined to customers on <c>customer_id</c>, then a filter and a summary on the joined columns.</summary>
        private static JsonArray JoinFilterSummarise(JsonArray tables, JsonObject filter, JsonObject summarise)
        {
            var joined = ColumnNames(tables, "orders").Concat(ColumnNames(tables, "customers")).ToList();
            filter["Id"] = "flt"; filter["Type"] = "Filter"; filter["Inputs"] = new JsonArray("jn");
            summarise["Id"] = "sum"; summarise["Type"] = "Summarize"; summarise["Inputs"] = new JsonArray("flt");
            ResolveColumns(filter, joined);
            ResolveColumns(summarise, joined);
            return Nodes(
                new JsonObject { ["Id"] = "ord", ["Type"] = "Data Table", ["Table"] = "orders" },
                new JsonObject { ["Id"] = "cus", ["Type"] = "Data Table", ["Table"] = "customers" },
                new JsonObject
                {
                    ["Id"] = "jn", ["Type"] = "Join", ["Inputs"] = new JsonArray("ord", "cus"),
                    ["JoinType"] = "Inner", ["Table1Column"] = "customer_id", ["Table2Column"] = "customer_id"
                },
                filter,
                summarise);
        }

        /// <summary>Replaces column names written as "@name" with their index in <paramref name="columns"/>.</summary>
        private static void ResolveColumns(JsonObject node, List<string> columns)
        {
            foreach (var key in node.Select(p => p.Key).ToList())
            {
                switch (node[key])
                {
                    case JsonValue v when v.GetValueKind() == JsonValueKind.String && v.GetValue<string>().StartsWith('@'):
                        node[key] = Index(columns, v.GetValue<string>()[1..]);
                        break;
                    case JsonArray arr:
                        node[key] = new JsonArray(arr.Select(e =>
                            e is JsonValue ev && ev.GetValueKind() == JsonValueKind.String && ev.GetValue<string>().StartsWith('@')
                                ? (JsonNode)Index(columns, ev.GetValue<string>()[1..])
                                : e?.DeepClone()).ToArray());
                        break;
                }
            }
        }

        private async Task<JsonNode> PreviewAsync(int connectionId, JsonArray nodes, string nodeId)
        {
            using var response = await Send(HttpMethod.Post, $"/api/v1/connections/{connectionId}/preview",
                new JsonObject { ["nodes"] = nodes.DeepClone(), ["nodeId"] = nodeId, ["start"] = 0, ["length"] = 1000 });
            var body = await Ok(response);
            _output.WriteLine(body["sql"]?.GetValue<string>());
            return body;
        }

        // ------------------------------------------------------------------ connection test

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task ConnectionTest_SucceedsWithTheRightPassword_AndReportsAWrongOne(string type)
        {
            await SignInAsync();

            using (var ok = await Send(HttpMethod.Post, "/api/v1/connections/test", ConnectionBody(type)))
            {
                var body = await Ok(ok);
                Assert.True(body.GetValue<bool>("ok"), $"connection test failed: {body.ToJsonString()}");
            }

            using (var wrong = await Send(HttpMethod.Post, "/api/v1/connections/test", ConnectionBody(type, password: "not-the-password")))
            {
                var body = await Ok(wrong);
                Assert.False(body.GetValue<bool>("ok"));
                Assert.False(string.IsNullOrWhiteSpace(body["error"]?.GetValue<string>()));
            }

            int id = await CreateConnectionAsync(type);
            using var status = await _client.GetAsync($"/api/v1/connections/{id}/status");
            Assert.Equal("ok", (await Ok(status)).GetValue<string>("status"));
        }

        // ------------------------------------------------------------------ introspection

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Tables_ListTheSampleSchema_WithPrimaryAndForeignKeys(string type)
        {
            await SignInAsync();
            int id = await CreateConnectionAsync(type);
            var tables = await TablesAsync(id);
            _output.WriteLine(tables.ToJsonString());

            Assert.Equal(new[] { "customers", "order_items", "orders", "products" },
                tables.Select(t => t.GetValue<string>("name")).ToArray());
            Assert.Equal(new[] { "customers", "order_items", "orders", "products" },
                tables.Select(t => t.GetValue<string>("displayName")).ToArray());

            var expectedColumns = new Dictionary<string, string[]>
            {
                ["customers"] = new[] { "customer_id", "name", "city", "country", "signed_up_on" },
                ["products"] = new[] { "product_id", "name", "category", "unit_price" },
                ["orders"] = new[] { "order_id", "customer_id", "order_date", "status", "total_amount" },
                ["order_items"] = new[] { "order_item_id", "order_id", "product_id", "quantity" },
            };
            var primaryKeys = new Dictionary<string, string>
            {
                ["customers"] = "customer_id", ["products"] = "product_id", ["orders"] = "order_id", ["order_items"] = "order_item_id"
            };
            var foreignKeys = new Dictionary<(string, string), (string, string)>
            {
                [("orders", "customer_id")] = ("customers", "customer_id"),
                [("order_items", "order_id")] = ("orders", "order_id"),
                [("order_items", "product_id")] = ("products", "product_id"),
            };

            foreach (var (table, columns) in expectedColumns)
            {
                var actual = Table(tables, table).GetValue<JsonArray>("columns").Cast<JsonObject>().ToList();
                Assert.Equal(columns.OrderBy(c => c, StringComparer.Ordinal), actual.Select(c => c.GetValue<string>("name")).OrderBy(c => c, StringComparer.Ordinal));
                foreach (var column in actual)
                {
                    string name = column.GetValue<string>("name");
                    Assert.False(string.IsNullOrEmpty(column["dataType"]?.GetValue<string>()), $"{table}.{name} has no data type");
                    Assert.True(column.GetValue<bool>("isPrimaryKey") == (primaryKeys[table] == name), $"{table}.{name} isPrimaryKey");

                    string refTable = column["referencesTable"]?.GetValue<string>();
                    string refColumn = column["referencesColumn"]?.GetValue<string>();
                    if (foreignKeys.TryGetValue((table, name), out var parent))
                    {
                        Assert.Equal(parent, (refTable, refColumn));
                    }
                    else
                    {
                        Assert.True(refTable == null && refColumn == null, $"{table}.{name} unexpectedly references {refTable}.{refColumn}");
                    }
                }
            }

            var amountType = ((JsonObject)Table(tables, "orders").GetValue<JsonArray>("columns")
                .Single(c => c.GetValue<string>("name") == "total_amount")).GetValue<string>("dataType");
            Assert.Contains(amountType, new[] { "numeric", "decimal" });
        }

        /// <summary>
        /// Every selected database. MySQL has no schemas inside a database, so its row is a no-op in
        /// the schema test; keeping it means the theory always has data (xUnit fails a theory with
        /// none, e.g. when only mysql is selected).
        /// </summary>
        public static IEnumerable<object[]> SchemaDatabases() => Databases();

        /// <summary>Runs SQL on a live database directly (test setup, not through QueryTree).</summary>
        private static void Execute(string type, params string[] statements)
        {
            var body = ConnectionBody(type);
            var dbType = type == "sqlserver" ? QueryTree.Enums.DatabaseType.SQLServer : QueryTree.Enums.DatabaseType.PostgreSQL;
            using var conn = new QueryTree.Managers.DbConnectionFactory().Create(dbType,
                body.GetValue<string>("server"), body.GetValue<int>("port"), body.GetValue<string>("username"),
                body.GetValue<string>("password"), body.GetValue<string>("databaseName"));
            conn.Open();
            foreach (var sql in statements)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Regression: a table in another schema whose primary key constraint has the same name
        /// as one in the default schema (PostgreSQL names both "customers_pkey") made the
        /// introspection query return the key columns twice, and GET /tables failed with 502.
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(SchemaDatabases))]
        public async Task Tables_WithAConstraintNameReusedInAnotherSchema_LoadAndQuery(string type)
        {
            if (type == "mysql") return; // no schemas within a database
            await SignInAsync();
            const string schema = "qt_matrix";
            string main = type == "sqlserver" ? "dbo" : "public";
            string Drop() => type == "sqlserver"
                ? $"IF OBJECT_ID('{schema}.customers') IS NOT NULL DROP TABLE {schema}.customers; IF SCHEMA_ID('{schema}') IS NOT NULL DROP SCHEMA {schema};"
                : $"DROP SCHEMA IF EXISTS {schema} CASCADE";

            Execute(type, Drop());
            try
            {
                Execute(type,
                    type == "sqlserver" ? $"EXEC('CREATE SCHEMA {schema}')" : $"CREATE SCHEMA {schema}",
                    // SQL Server's seed PK has a generated name: give the other schema's table the
                    // same name, as PostgreSQL does by default.
                    type == "sqlserver"
                        ? $"DECLARE @pk sysname = (SELECT name FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID('dbo.customers') AND type = 'PK'); " +
                          $"EXEC('CREATE TABLE {schema}.customers (id INT CONSTRAINT [' + @pk + '] PRIMARY KEY, label NVARCHAR(20), owner_id INT CONSTRAINT fk_qt_owner REFERENCES dbo.customers (customer_id))')"
                        : $"CREATE TABLE {schema}.customers (id INT PRIMARY KEY, label TEXT, owner_id INT CONSTRAINT fk_qt_owner REFERENCES public.customers (customer_id))",
                    $"INSERT INTO {schema}.customers (id, label, owner_id) VALUES (1, 'one', 2), (2, 'two', 3)");

                int id = await CreateConnectionAsync(type);
                var tables = await TablesAsync(id);
                _output.WriteLine(tables.ToJsonString());

                Assert.Equal(new[] { "customers", "order_items", "orders", "products", "qt_matrix.customers" },
                    tables.Select(t => t.GetValue<string>("displayName")).ToArray());

                var mainCustomers = tables.Cast<JsonObject>().Single(t => t.GetValue<string>("displayName") == "customers");
                var mainColumns = mainCustomers.GetValue<JsonArray>("columns").Cast<JsonObject>().ToList();
                Assert.Equal(5, mainColumns.Count);
                Assert.Equal(new[] { "customer_id" }, mainColumns.Where(c => c.GetValue<bool>("isPrimaryKey")).Select(c => c.GetValue<string>("name")));

                var other = tables.Cast<JsonObject>().Single(t => t.GetValue<string>("displayName") == "qt_matrix.customers");
                var otherColumns = other.GetValue<JsonArray>("columns").Cast<JsonObject>().ToList();
                Assert.Equal(new[] { "id", "label", "owner_id" }, otherColumns.Select(c => c.GetValue<string>("name")).OrderBy(n => n, StringComparer.Ordinal));
                Assert.Equal(new[] { "id" }, otherColumns.Where(c => c.GetValue<bool>("isPrimaryKey")).Select(c => c.GetValue<string>("name")));
                var owner = otherColumns.Single(c => c.GetValue<string>("name") == "owner_id");
                Assert.Equal(("customers", "customer_id"), (owner["referencesTable"]?.GetValue<string>(), owner["referencesColumn"]?.GetValue<string>()));

                // the other schema's table can be reported on, joined to the default schema's
                var nodes = Nodes(
                    new JsonObject { ["Id"] = "qt", ["Type"] = "Data Table", ["Table"] = "qt_matrix.customers" },
                    new JsonObject { ["Id"] = "cus", ["Type"] = "Data Table", ["Table"] = "customers" },
                    new JsonObject
                    {
                        ["Id"] = "jn", ["Type"] = "Join", ["Inputs"] = new JsonArray("qt", "cus"),
                        ["JoinType"] = "Inner", ["Table1Column"] = "owner_id", ["Table2Column"] = "customer_id"
                    });
                var results = await PreviewAsync(id, nodes, "jn");
                var joined = otherColumns.Select(c => c.GetValue<string>("name")).Concat(mainColumns.Select(c => c.GetValue<string>("name"))).ToList();
                var pairs = results.GetValue<JsonArray>("rows")
                    .Select(r => (Label: r[Index(joined, "label")].GetValue<string>(), City: r[otherColumns.Count + Index(mainColumns.Select(c => c.GetValue<string>("name")).ToList(), "city")].GetValue<string>()))
                    .OrderBy(p => p.Label, StringComparer.Ordinal)
                    .ToArray();
                Assert.Equal(new[] { ("one", "Seattle"), ("two", "Hamburg") }, pairs);
            }
            finally
            {
                Execute(type, Drop());
            }
        }

        // ------------------------------------------------------------------ reports

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task SavedReport_JoinFilterSummarise_ReturnsTheExpectedRows(string type)
        {
            await SignInAsync();
            int id = await CreateConnectionAsync(type);
            var tables = await TablesAsync(id);

            // Shipped orders per customer country: number of orders and their total value.
            var nodes = JoinFilterSummarise(tables,
                new JsonObject { ["FilterColumnIndex"] = "@status", ["Operator"] = "EqualTo", ["FilterValue1"] = "Shipped" },
                new JsonObject
                {
                    ["GroupByColumnIndexes"] = new JsonArray("@country"), ["GroupByFunctions"] = new JsonArray("1"),
                    ["AggFunctions"] = new JsonArray("1", "2"), ["AggColumnIndexes"] = new JsonArray("@order_id", "@total_amount")
                });

            var definition = new JsonObject { ["Nodes"] = nodes, ["SelectedNodeId"] = "sum" }.ToJsonString();
            using var save = await Send(HttpMethod.Post, "/api/v1/queries",
                new JsonObject { ["connectionId"] = id, ["name"] = "Shipped by country", ["queryDefinition"] = definition });
            int queryId = (await Ok(save, HttpStatusCode.Created)).GetValue<int>("id");

            using var response = await _client.GetAsync($"/api/v1/queries/{queryId}/results?start=0&length=100");
            var results = await Ok(response);
            _output.WriteLine(results.ToJsonString());

            Assert.Equal(new[] { "country", "Count", "Total total_amount" },
                results.GetValue<JsonArray>("columns").Select(c => c.GetValue<string>()).ToArray());

            var expected = Orders.Where(o => o.Status == "Shipped")
                .GroupBy(o => CustomerCountries[o.CustomerId - 1])
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => (Country: g.Key, Count: g.Count(), Total: g.Sum(o => o.Amount)))
                .ToList();
            var actual = results.GetValue<JsonArray>("rows")
                .Select(r => (Country: r[0].GetValue<string>(), Count: (int)Dec(r[1]), Total: Dec(r[2])))
                .OrderBy(r => r.Country, StringComparer.Ordinal)
                .ToList();

            Assert.Equal(expected.Count, results.GetValue<int>("rowCount"));
            Assert.Equal(expected, actual);
        }

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_NumericFilter_MonthlySummary_WithAverageAndMedian(string type)
        {
            await SignInAsync();
            int id = await CreateConnectionAsync(type);
            var tables = await TablesAsync(id);

            // US orders over 250 by month: count, average and median order value.
            var nodes = JoinFilterSummarise(tables,
                new JsonObject { ["FilterColumnIndex"] = "@total_amount", ["Operator"] = "GreaterThan", ["FilterValue1"] = "250" },
                new JsonObject
                {
                    ["GroupByColumnIndexes"] = new JsonArray("@order_date"), ["GroupByFunctions"] = new JsonArray("2"),
                    ["AggFunctions"] = new JsonArray("1", "5", "6"), ["AggColumnIndexes"] = new JsonArray("@order_id", "@total_amount", "@total_amount")
                });
            // a second filter on the joined customer column, between the first filter and the summary
            var joined = ColumnNames(tables, "orders").Concat(ColumnNames(tables, "customers")).ToList();
            nodes.Insert(4, new JsonObject
            {
                ["Id"] = "flt2", ["Type"] = "Filter", ["Inputs"] = new JsonArray("flt"),
                ["FilterColumnIndex"] = Index(joined, "country"), ["Operator"] = "EqualTo", ["FilterValue1"] = "USA"
            });
            ((JsonObject)nodes[5])["Inputs"] = new JsonArray("flt2");

            var results = await PreviewAsync(id, nodes, "sum");
            _output.WriteLine(results.ToJsonString());

            Assert.Equal(new[] { "order_date Month", "Count", "Average total_amount", "Median total_amount" },
                results.GetValue<JsonArray>("columns").Select(c => c.GetValue<string>()).ToArray());

            static decimal Median(IEnumerable<decimal> values)
            {
                var sorted = values.OrderBy(v => v).ToArray();
                int mid = sorted.Length / 2;
                return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
            }

            var expected = Orders.Where(o => o.Amount > 250 && CustomerCountries[o.CustomerId - 1] == "USA")
                .GroupBy(o => o.Date.Month) // the month number (docs/reports.md); the seed is all 2025
                .OrderBy(g => g.Key)
                .Select(g => (Month: g.Key, Count: g.Count(), Average: g.Average(o => o.Amount), Median: Median(g.Select(o => o.Amount))))
                .ToList();

            var rows = results.GetValue<JsonArray>("rows").Select(r => (JsonArray)r)
                .Select(r => (Month: (int)Dec(r[0]), Count: (int)Dec(r[1]), Average: Dec(r[2]), Median: Dec(r[3])))
                .OrderBy(r => r.Month)
                .ToList();

            Assert.Equal(expected.Select(e => (e.Month, e.Count)), rows.Select(r => (r.Month, r.Count)));
            for (int i = 0; i < expected.Count; i++)
            {
                // averages differ in scale per database (and SQL Server truncates to the column's
                // scale + a few digits), so compare to the cent
                Assert.True(Math.Abs(expected[i].Average - rows[i].Average) < 0.01m, $"month {expected[i].Month} average: expected {expected[i].Average}, got {rows[i].Average}");
                Assert.True(Math.Abs(expected[i].Median - rows[i].Median) < 0.01m, $"month {expected[i].Month} median: expected {expected[i].Median}, got {rows[i].Median}");
            }
        }
    }

    /// <summary>
    /// A theory that only runs when <c>QUERYTREE_LIVE_DB_TESTS</c> is set: <c>1</c>, <c>true</c> or
    /// <c>all</c> for every database, or a comma list of connection types (<c>sqlserver</c>,
    /// <c>postgresql</c>, <c>mysql</c>) to run only those.
    /// </summary>
    public sealed class LiveDatabaseTheoryAttribute : TheoryAttribute
    {
        public const string Variable = "QUERYTREE_LIVE_DB_TESTS";

        public LiveDatabaseTheoryAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            {
                Skip = $"Needs live databases: set {Variable}=1 (see docker/live-db-tests.sh and docs/dev.md).";
            }
        }
    }
}
