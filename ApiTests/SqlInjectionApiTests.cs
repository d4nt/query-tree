using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QueryTree.Managers;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Malicious report definitions sent through save, preview and results. The user's
    /// database is a real SQLite file standing in for MySQL/PostgreSQL/SQL Server (it accepts
    /// each dialect's identifier quoting, CTEs, LIMIT and @name parameters), so the tests run
    /// the SQL the Engine generates and check the data is untouched and nothing leaks.
    /// </summary>
    public class SqlInjectionApiTests : IDisposable
    {
        private const string TrickyName = "O'Brien \\ -- Zoë ✓ \"x\"";

        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private readonly SqliteTarget _target = new SqliteTarget();
        private string _token;

        public SqlInjectionApiTests()
        {
            _factory = new QueryTreeFactory(b => b.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbManager>();
                services.AddTransient<DbManager>(sp => new SqliteBackedDbManager(
                    _target,
                    sp.GetRequiredService<IPasswordManager>(),
                    sp.GetRequiredService<IMemoryCache>(),
                    sp.GetRequiredService<IConfiguration>(),
                    sp.GetRequiredService<ILoggerFactory>()));
            }));
            _target.Path = System.IO.Path.Combine(_factory.WorkDir, "userdb.sqlite");
            _target.Seed(TrickyName);
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            _factory.Dispose();
        }

        // ------------------------------------------------------------------ helpers

        private async Task<int> SignInWithConnectionAsync(string type = "mysql")
        {
            var user = await TestingAuth.CreateUserAsync(_factory, $"injection-{Guid.NewGuid():N}@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);

            var body = new JsonObject
            {
                ["name"] = "Target", ["type"] = type, ["server"] = "db.example.com", ["port"] = 3306,
                ["username"] = "u", ["databaseName"] = "sales", ["password"] = "p", ["useSsh"] = false
            };
            using var create = await Send(HttpMethod.Post, "/api/v1/connections", body);
            create.EnsureSuccessStatusCode();
            return (await create.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
        }

        private Task<HttpResponseMessage> Send(HttpMethod method, string url, JsonNode body) =>
            _client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) }, _token));

        private static JsonObject Table(string id = "t1", string table = "employees") =>
            new JsonObject { ["Id"] = id, ["Type"] = "Data Table", ["Table"] = table };

        private static JsonObject Filter(int column, string op, string value, string id = "f1", string input = "t1") =>
            new JsonObject
            {
                ["Id"] = id, ["Type"] = "Filter", ["Inputs"] = new JsonArray(input),
                ["FilterColumnIndex"] = column, ["Operator"] = op, ["FilterValue1"] = value
            };

        private static JsonArray Nodes(params JsonObject[] nodes) => new JsonArray(nodes.Select(n => (JsonNode)n).ToArray());

        private static string Definition(JsonArray nodes, string selected) =>
            new JsonObject { ["Nodes"] = nodes.DeepClone(), ["SelectedNodeId"] = selected }.ToJsonString();

        private Task<HttpResponseMessage> Preview(int connectionId, JsonArray nodes, string nodeId) =>
            Send(HttpMethod.Post, $"/api/v1/connections/{connectionId}/preview",
                new JsonObject { ["nodes"] = nodes.DeepClone(), ["nodeId"] = nodeId, ["start"] = 0, ["length"] = 100 });

        private async Task<HttpResponseMessage> SaveQuery(int connectionId, string definition) =>
            await Send(HttpMethod.Post, "/api/v1/queries",
                new JsonObject { ["connectionId"] = connectionId, ["name"] = "r", ["queryDefinition"] = definition });

        /// <summary>Stores a definition directly, as an old or tampered row would be (no save-time checks).</summary>
        private int StoreQuery(int connectionId, string definition) => _factory.WithDb(db =>
        {
            var q = new Query { DatabaseConnectionID = connectionId, Name = "stored", QueryDefinition = definition, CreatedOn = DateTime.UtcNow, LastEditedOn = DateTime.UtcNow };
            db.Queries.Add(q);
            db.SaveChanges();
            return q.QueryID;
        });

        private static async Task<string> ErrorCode(HttpResponseMessage response) =>
            (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<string>("code");

        private static async Task<JsonArray> Rows(HttpResponseMessage response)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {text}");
            return JsonNode.Parse(text)!.GetValue<JsonArray>("rows");
        }

        private void AssertDataIntact()
        {
            Assert.Equal(3, _target.Count("employees"));
            Assert.Equal(1, _target.Count("secrets"));
        }

        public static readonly string[] UnsafeIds =
        {
            "t1 AS (SELECT 1); DROP TABLE employees; --",
            "t1 a",
            "t1;",
            "t1\"",
            "t1`",
            "t1]",
            "x/*",
            "ünï",
            "t1\n",
        };

        public static IEnumerable<object[]> UnsafeIdData() => UnsafeIds.Select(id => new object[] { id });

        // ------------------------------------------------------------------ node ids: save

        [Theory]
        [MemberData(nameof(UnsafeIdData))]
        public async Task Save_WithUnsafeNodeId_Returns400(string id)
        {
            int connectionId = await SignInWithConnectionAsync();
            var definition = Definition(Nodes(Table(id)), id);

            using var create = await SaveQuery(connectionId, definition);
            Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
            Assert.Equal("validation", await ErrorCode(create));
            Assert.Equal(0, _factory.WithDb(db => db.Queries.Count()));

            // updating an existing report to the same definition is refused too
            var safe = Definition(Nodes(Table()), "t1");
            using var ok = await SaveQuery(connectionId, safe);
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
            int queryId = (await ok.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
            var stored = _factory.WithDb(db => db.Queries.Single().QueryDefinition); // saved at the current SchemaVersion

            using var update = await Send(HttpMethod.Put, $"/api/v1/queries/{queryId}",
                new JsonObject { ["name"] = "r", ["queryDefinition"] = definition });
            Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
            Assert.Equal(stored, _factory.WithDb(db => db.Queries.Single().QueryDefinition));
        }

        [Theory]
        [InlineData("abc", "ABC")]
        [InlineData("a-b", "a_b")]
        public async Task Save_WithNodeIdsThatClashIgnoringCase_Returns400(string first, string second)
        {
            int connectionId = await SignInWithConnectionAsync();
            var definition = Definition(Nodes(Table(first), Filter(1, "EqualTo", "x", id: second, input: first)), second);

            using var create = await SaveQuery(connectionId, definition);
            Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
            var body = await create.Content.ReadAsStringAsync();
            Assert.Contains("unique", body);
        }

        [Fact]
        public async Task Save_WithSafeIds_IsAccepted()
        {
            int connectionId = await SignInWithConnectionAsync();
            var definition = Definition(Nodes(Table("0f8fad5b-d9cb-469f-a165-70867728950e"), Filter(1, "EqualTo", "x", id: "aB3xYz", input: "0f8fad5b-d9cb-469f-a165-70867728950e")), "aB3xYz");

            using var create = await SaveQuery(connectionId, definition);
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        }

        // ------------------------------------------------------------------ node ids: preview + results

        [Theory]
        [MemberData(nameof(UnsafeIdData))]
        public async Task Preview_WithUnsafeNodeId_Returns400_AndRunsNothing(string id)
        {
            int connectionId = await SignInWithConnectionAsync();

            using var response = await Preview(connectionId, Nodes(Table(id)), id);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("validation", await ErrorCode(response));
            Assert.Equal(0, _target.Connections);
            AssertDataIntact();
        }

        [Fact]
        public async Task Preview_WithClashingNodeIds_Returns400_AndRunsNothing()
        {
            int connectionId = await SignInWithConnectionAsync("postgresql");

            using var response = await Preview(connectionId, Nodes(Table("abc"), Filter(1, "EqualTo", "x", id: "ABC", input: "abc")), "ABC");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(0, _target.Connections);
        }

        [Theory]
        [MemberData(nameof(UnsafeIdData))]
        public async Task Results_ForStoredDefinitionWithUnsafeNodeId_Returns422_AndRunsNothing(string id)
        {
            int connectionId = await SignInWithConnectionAsync();
            int queryId = StoreQuery(connectionId, Definition(Nodes(Table(id)), id));

            foreach (var path in new[] { $"/api/v1/queries/{queryId}/results", $"/api/v1/queries/{queryId}/export" })
            {
                using var response = await _client.GetAsync(path);
                Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
                Assert.Equal("invalid_definition", await ErrorCode(response));
            }

            Assert.Equal(0, _target.Connections);
            AssertDataIntact();
        }

        // ------------------------------------------------------------------ filter values

        public static IEnumerable<object[]> FilterInjections() => new[]
        {
            // dialect, column (0 = ID int, 1 = Name varchar), operator, value, expected row count
            new object[] { "mysql", 1, "EqualTo", "x' OR '1'='1", 0 },
            new object[] { "mysql", 1, "EqualTo", "\\' OR 1=1 -- ", 0 },
            new object[] { "mysql", 1, "EqualTo", "'; DROP TABLE employees; --", 0 },
            new object[] { "mysql", 1, "Contains", "%' OR '1'='1", 0 },
            new object[] { "mysql", 1, "EqualTo", "x' UNION SELECT 99, secret FROM secrets --", 0 },
            new object[] { "mysql", 0, "GreaterThan", "0 OR 1=1", 0 },
            new object[] { "mysql", 0, "GreaterThan", "0; DROP TABLE employees", 0 },
            new object[] { "mysql", 0, "EqualTo", "1 UNION SELECT 99, secret FROM secrets", 0 },
            new object[] { "postgresql", 1, "EqualTo", "x' OR '1'='1", 0 },
            new object[] { "postgresql", 1, "EqualTo", "'); DROP TABLE employees; --", 0 },
            new object[] { "postgresql", 0, "GreaterThan", "0) OR (1=1", 0 },
            new object[] { "sqlserver", 0, "GreaterThan", "0 OR 1=1", 0 },
            new object[] { "sqlserver", 0, "EqualTo", "2) OR (1=1", 0 },
            new object[] { "sqlserver", 0, "GreaterThan", "0; DROP TABLE employees; --", 0 },
            // values with quotes, backslashes, -- and unicode match exactly, and only, themselves
            new object[] { "mysql", 1, "EqualTo", TrickyName, 1 },
            new object[] { "postgresql", 1, "EqualTo", TrickyName, 1 },
            new object[] { "mysql", 1, "StartsWith", "O'Brien \\", 1 },
            new object[] { "mysql", 0, "GreaterThan", "1", 2 },
            new object[] { "sqlserver", 0, "GreaterThan", "1", 2 },
        };

        [Theory]
        [MemberData(nameof(FilterInjections))]
        public async Task FilterValue_Injection_IsInert_InPreviewAndResults(string type, int column, string op, string value, int expectedRows)
        {
            int connectionId = await SignInWithConnectionAsync(type);
            var nodes = Nodes(Table(), Filter(column, op, value));

            using (var preview = await Preview(connectionId, nodes, "f1"))
            {
                var rows = await Rows(preview);
                Assert.Equal(expectedRows, rows.Count);
            }
            AssertDataIntact();

            using var save = await SaveQuery(connectionId, Definition(nodes, "f1"));
            Assert.Equal(HttpStatusCode.Created, save.StatusCode);
            int queryId = (await save.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            using (var results = await _client.GetAsync($"/api/v1/queries/{queryId}/results"))
            {
                var rows = await Rows(results);
                Assert.Equal(expectedRows, rows.Count);
                Assert.DoesNotContain("top-secret", rows.ToJsonString());
            }
            AssertDataIntact();
        }

        [Theory]
        [InlineData("mysql")]
        [InlineData("postgresql")]
        public async Task FilterValue_TrickyText_IsReturnedVerbatim(string type)
        {
            int connectionId = await SignInWithConnectionAsync(type);

            using var preview = await Preview(connectionId, Nodes(Table(), Filter(1, "EqualTo", TrickyName)), "f1");
            var rows = await Rows(preview);

            var row = Assert.Single(rows);
            Assert.Equal(TrickyName, row![1]!.GetValue<string>());
        }

        // ------------------------------------------------------------------ identifiers

        [Theory]
        [InlineData("mysql", "x` FROM employees; DROP TABLE employees; --")]
        [InlineData("postgresql", "x\" FROM employees; DROP TABLE employees; --")]
        public async Task ColumnAlias_Injection_IsInert(string type, string alias)
        {
            int connectionId = await SignInWithConnectionAsync(type);
            var select = new JsonObject
            {
                ["Id"] = "s1", ["Type"] = "Select", ["Inputs"] = new JsonArray("t1"),
                ["IncludedColumnIndexes"] = new JsonArray(1), ["ColumnAliases"] = new JsonArray(alias)
            };
            var nodes = Nodes(Table(), select);

            using (var preview = await Preview(connectionId, nodes, "s1"))
            {
                var text = await preview.Content.ReadAsStringAsync();
                Assert.True(preview.StatusCode == HttpStatusCode.OK, text);
                var columns = JsonNode.Parse(text)!.GetValue<JsonArray>("columns");
                Assert.Equal(alias, Assert.Single(columns)!.GetValue<string>());
            }

            using var save = await SaveQuery(connectionId, Definition(nodes, "s1"));
            int queryId = (await save.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
            using (var results = await _client.GetAsync($"/api/v1/queries/{queryId}/results"))
            {
                Assert.Equal(3, (await Rows(results)).Count);
            }
            AssertDataIntact();
        }

        [Theory]
        [InlineData("mysql", "employees` AS t; DROP TABLE employees; --")]
        [InlineData("postgresql", "employees\" AS t; DROP TABLE employees; --")]
        [InlineData("sqlserver", "employees] AS t; DROP TABLE employees; --")]
        [InlineData("mysql", "secrets_view")]
        public async Task TableName_NotInSchema_IsRefused(string type, string table)
        {
            int connectionId = await SignInWithConnectionAsync(type);
            var nodes = Nodes(Table(table: table));

            using (var preview = await Preview(connectionId, nodes, "t1"))
            {
                Assert.Equal(HttpStatusCode.BadRequest, preview.StatusCode);
                Assert.Contains("does not exist", await preview.Content.ReadAsStringAsync());
            }

            int queryId = StoreQuery(connectionId, Definition(nodes, "t1"));
            using (var results = await _client.GetAsync($"/api/v1/queries/{queryId}/results"))
            {
                Assert.Equal(HttpStatusCode.UnprocessableEntity, results.StatusCode);
                Assert.Equal("invalid_definition", await ErrorCode(results));
            }
            AssertDataIntact();
        }
        [Fact]
        public async Task Results_ForStoredDefinitionWithUnknownSelectedNode_Returns422()
        {
            int connectionId = await SignInWithConnectionAsync();
            int queryId = StoreQuery(connectionId, Definition(Nodes(Table()), "nope"));

            using (var results = await _client.GetAsync($"/api/v1/queries/{queryId}/results"))
            {
                Assert.Equal(HttpStatusCode.UnprocessableEntity, results.StatusCode);
                Assert.Equal("invalid_definition", await ErrorCode(results));
            }
            AssertDataIntact();
        }

        [Fact]
        public async Task Results_WithOrphanNodeOnUnknownTable_StillRun()
        {
            int connectionId = await SignInWithConnectionAsync();
            var nodes = Nodes(Table(), Table("old", table: "dropped_table"));
            int queryId = StoreQuery(connectionId, Definition(nodes, "t1"));

            using (var results = await _client.GetAsync($"/api/v1/queries/{queryId}/results"))
            {
                Assert.Equal(3, (await Rows(results)).Count);
            }

            int brokenId = StoreQuery(connectionId, Definition(nodes, "old"));
            using (var results = await _client.GetAsync($"/api/v1/queries/{brokenId}/results"))
            {
                Assert.Equal(HttpStatusCode.UnprocessableEntity, results.StatusCode);
                Assert.Equal("invalid_definition", await ErrorCode(results));
            }
            AssertDataIntact();
        }

        // ------------------------------------------------------------------ Median

        private static JsonObject Median(int column, string input) =>
            new JsonObject
            {
                ["Id"] = "m1", ["Type"] = "Summarize", ["Inputs"] = new JsonArray(input),
                ["GroupByColumnIndexes"] = new JsonArray(), ["GroupByFunctions"] = new JsonArray(),
                ["AggColumnIndexes"] = new JsonArray(column, 0), ["AggFunctions"] = new JsonArray("6", "1")
            };

        [Theory]
        [InlineData("mysql", 1, "DoesNotEqual", "Alice")]
        [InlineData("sqlserver", 0, "GreaterThan", "1")]
        public async Task Median_AfterAFilter_IsTheMiddleOfTheRemainingRows(string type, int column, string op, string value)
        {
            // SQLite runs the SQL Server / MySQL form (window columns over the input). Both filters
            // leave IDs 2 and 3 (the MySQL one through a bind parameter; SQL Server's text compare
            // uses a collation SQLite lacks): an even count, so the two middle values are averaged.
            int connectionId = await SignInWithConnectionAsync(type);
            var nodes = Nodes(Table(), Filter(column, op, value), Median(0, "f1"));

            using var preview = await Preview(connectionId, nodes, "m1");
            var row = Assert.Single(await Rows(preview));
            Assert.Equal(2.5, row![0]!.GetValue<double>());
            Assert.Equal(2, row[1]!.GetValue<long>());
            AssertDataIntact();
        }

        [Theory]
        [InlineData("mysql")]
        [InlineData("postgresql")]
        [InlineData("sqlserver")]
        public async Task Median_OnATextColumn_IsRefusedWithAClearMessage(string type)
        {
            // The SPA only offers number columns; a crafted definition gets a validation error
            // (preview) or invalid_definition (stored report), not a database error.
            int connectionId = await SignInWithConnectionAsync(type);
            var nodes = Nodes(Table(), Median(1, "t1"));

            using (var preview = await Preview(connectionId, nodes, "m1"))
            {
                Assert.Equal(HttpStatusCode.BadRequest, preview.StatusCode);
                var error = (await preview.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
                Assert.Equal("validation", error.GetValue<string>("code"));
                Assert.StartsWith("Median needs a column of numbers, but 'Name' is varchar.", error.GetValue<string>("message"));
            }

            int queryId = StoreQuery(connectionId, Definition(nodes, "m1"));
            using (var results = await _client.GetAsync($"/api/v1/queries/{queryId}/results"))
            {
                Assert.Equal(HttpStatusCode.UnprocessableEntity, results.StatusCode);
                Assert.Equal("invalid_definition", await ErrorCode(results));
            }
            AssertDataIntact();
        }

        // ------------------------------------------------------------------ connection strings

        [Fact]
        public void ConnectionString_ValuesCannotAddKeywords()
        {
            var factory = new DbConnectionFactory();
            const string password = "p;AllowLoadLocalInfile=true;Integrated Security=true;Include Error Detail=true";
            const string user = "u;Database=other";

            var mysql = new MySql.Data.MySqlClient.MySqlConnectionStringBuilder(
                factory.ConnectionString(QueryTree.Enums.DatabaseType.MySQL, "db", 3306, user, password, "sales"));
            Assert.Equal(password, mysql.Password);
            Assert.Equal(user, mysql.UserID);
            Assert.Equal("sales", mysql.Database);
            Assert.False(mysql.AllowLoadLocalInfile);

            var postgres = new Npgsql.NpgsqlConnectionStringBuilder(
                factory.ConnectionString(QueryTree.Enums.DatabaseType.PostgreSQL, "db", 5432, user, password, "sales"));
            Assert.Equal(password, postgres.Password);
            Assert.Equal("sales", postgres.Database);
            Assert.False(postgres.IncludeErrorDetail);

            var sqlServer = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
                factory.ConnectionString(QueryTree.Enums.DatabaseType.SQLServer, "db", 1433, user, password, "sales"));
            Assert.Equal(password, sqlServer.Password);
            Assert.Equal("sales", sqlServer.InitialCatalog);
            Assert.False(sqlServer.IntegratedSecurity);
        }
    }


    /// <summary>The SQLite file standing in for a user's database, plus a count of connections opened.</summary>
    public sealed class SqliteTarget
    {
        public string Path { get; set; }
        public int Connections;

        public SqliteConnection Open()
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path, Pooling = false }.ToString());
            connection.Open();
            return connection;
        }

        public void Seed(string trickyName)
        {
            using var connection = Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "CREATE TABLE employees (ID INTEGER, Name TEXT);"
                + "INSERT INTO employees VALUES (1, 'Alice'), (2, 'Bob'), (3, $tricky);"
                + "CREATE TABLE secrets (secret TEXT); INSERT INTO secrets VALUES ('top-secret');";
            cmd.Parameters.AddWithValue("$tricky", trickyName);
            cmd.ExecuteNonQuery();
        }

        public long Count(string table)
        {
            using var connection = Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $t";
            cmd.Parameters.AddWithValue("$t", table);
            if ((long)cmd.ExecuteScalar()! == 0) return -1;
            cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
            return (long)cmd.ExecuteScalar()!;
        }
    }

    /// <summary>
    /// A DbManager whose "database" is the SQLite file: the schema is fixed (employees and
    /// secrets) and every connection opens the file, so the Engine's SQL really runs.
    /// </summary>
    public sealed class SqliteBackedDbManager : DbManager
    {
        private readonly SqliteTarget _target;

        public SqliteBackedDbManager(SqliteTarget target, IPasswordManager passwordManager, IMemoryCache cache, IConfiguration config, ILoggerFactory loggerFactory)
            : base(passwordManager, cache, config, loggerFactory)
        {
            _target = target;
        }

        public override DbModel GetDbModel(DatabaseConnection connection)
        {
            var model = new DbModel { Name = connection.DatabaseName };
            model.Tables.Add(MakeTable("employees", ("ID", "int"), ("Name", "varchar")));
            model.Tables.Add(MakeTable("secrets", ("secret", "varchar")));
            return model;
        }

        private static DbTable MakeTable(string name, params (string Name, string Type)[] columns)
        {
            var table = new DbTable { Name = name, DisplayName = name };
            table.Columns.AddRange(columns.Select(c => new QueryTree.Models.DbColumn { Table = table, Name = c.Name, DataType = c.Type }));
            return table;
        }

        public override bool TryUseDbConnection(DatabaseConnection connection, Action<DbConnection> action, out string error)
        {
            error = null;
            System.Threading.Interlocked.Increment(ref _target.Connections);
            try
            {
                using var conn = _target.Open();
                action(conn);
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }
    }
}
