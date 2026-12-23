using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using QueryTree.Managers;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// What the matrix checks only on a real Snowflake account (seeded with
    /// <c>docker/seed/snowflake/</c>): key pair sign-in, introspection of several schemas,
    /// relative date filters, timestamps with and without a time zone, and name resolution.
    /// </summary>
    public partial class RealDatabaseMatrixApiTests
    {
        private const string OrderTimes = "SALES_EXTRA.ORDER_TIMES", LiveDates = "SALES_EXTRA.LIVE_DATES";

        /// <summary>
        /// The configured account, signing in with its password, or its key pair when no password
        /// is set. <paramref name="password"/>: this password instead.
        /// </summary>
        private static JsonObject SnowflakeBody(string password = null)
        {
            password ??= SnowflakeLiveAccount.Password;
            if (password == null) return SnowflakeKeyPairBody(SnowflakeLiveAccount.LoadPrivateKey().ExportPkcs8PrivateKeyPem());

            var body = SnowflakeAccountBody();
            body["authMethod"] = "password";
            body["password"] = password;
            return body;
        }

        private static JsonObject SnowflakeKeyPairBody(string privateKey, string passphrase = null)
        {
            var body = SnowflakeAccountBody();
            body["authMethod"] = "keypair";
            body["privateKey"] = privateKey;
            if (passphrase != null) body["privateKeyPassphrase"] = passphrase;
            return body;
        }

        private static JsonObject SnowflakeAccountBody() => new JsonObject
        {
            ["name"] = "Live snowflake (direct)",
            ["type"] = Snowflake,
            ["account"] = SnowflakeLiveAccount.Get(SnowflakeLiveAccount.Account),
            ["warehouse"] = SnowflakeLiveAccount.Get(SnowflakeLiveAccount.Warehouse),
            ["databaseName"] = SnowflakeLiveAccount.Get(SnowflakeLiveAccount.Database),
            ["schema"] = SnowflakeLiveAccount.Get(SnowflakeLiveAccount.Schema),
            ["role"] = SnowflakeLiveAccount.Get(SnowflakeLiveAccount.Role),
            ["username"] = SnowflakeLiveAccount.Get(SnowflakeLiveAccount.User),
            ["useSsh"] = false
        };

        // ------------------------------------------------------------------ key pair sign-in

        /// <summary>The configured key, sent unencrypted and encrypted (whichever way it was given).</summary>
        [LiveSnowflakeTheory(NeedsKeyPair = true)]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Snowflake_KeyPair_TestsTheConnectionAndRunsAReport(bool encrypted)
        {
            await SignInAsync();
            using var rsa = SnowflakeLiveAccount.LoadPrivateKey();
            const string passphrase = "live;pass=\"phrase'";
            var body = encrypted
                ? SnowflakeKeyPairBody(rsa.ExportEncryptedPkcs8PrivateKeyPem(passphrase,
                    new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 10_000)), passphrase)
                : SnowflakeKeyPairBody(rsa.ExportPkcs8PrivateKeyPem());

            using (var test = await Send(HttpMethod.Post, "/api/v1/connections/test", body))
            {
                var result = await Ok(test);
                Assert.True(result.GetValue<bool>("ok"), result.ToJsonString());
            }

            // Saved, the key comes from the password manager.
            using var create = await Send(HttpMethod.Post, "/api/v1/connections", body);
            int id = (await Ok(create, System.Net.HttpStatusCode.Created)).GetValue<int>("id");
            using (var status = await _client.GetAsync($"/api/v1/connections/{id}/status"))
                Assert.Equal("ok", (await Ok(status)).GetValue<string>("status"));

            var tables = await TablesAsync(id);
            var orders = ColumnNames(tables, "orders");
            var rows = await RowsAsync(id, Nodes(DataTable(tables, "ord", "orders"),
                FilterNode("flt", "ord", Index(orders, "status"), "EqualTo", "Pending"),
                SummarizeNode("sum", "flt", Array.Empty<(int, string)>(), (Count, 0))), "sum");
            Assert.Equal(Orders.Count(o => o.Status == "Pending"), (int)Dec(Assert.Single(rows)[0]));
        }

        [LiveSnowflakeFact(NeedsKeyPair = true)]
        public async Task Snowflake_KeyPair_TheUserDoesNotHave_FailsTheConnectionTest()
        {
            await SignInAsync();
            using var other = RSA.Create(2048);
            using var test = await Send(HttpMethod.Post, "/api/v1/connections/test", SnowflakeKeyPairBody(other.ExportPkcs8PrivateKeyPem()));
            var result = await Ok(test);
            _output.WriteLine(result.ToJsonString());
            Assert.False(result.GetValue<bool>("ok"));
            Assert.False(string.IsNullOrWhiteSpace(result["error"]?.GetValue<string>()));
        }

        // ------------------------------------------------------------------ introspection

        /// <summary>
        /// Columns come in their declared order (saved reports address them by index), and tables
        /// outside the connection's schema are listed as SCHEMA.TABLE.
        /// </summary>
        [LiveSnowflakeFact]
        public async Task Snowflake_Tables_KeepTheDeclaredColumnOrder_AndNameOtherSchemas()
        {
            await SignInAsync();
            var tables = await TablesAsync(await CreateConnectionAsync(Snowflake, Direct));
            _output.WriteLine(tables.ToJsonString());

            string[] Columns(string table) => Table(tables, table).GetValue<JsonArray>("columns")
                .Select(c => $"{c.GetValue<string>("name")} {c.GetValue<string>("dataType")}").ToArray();

            Assert.Equal(new[] { "CUSTOMER_ID NUMBER", "NAME TEXT", "CITY TEXT", "COUNTRY TEXT", "SIGNED_UP_ON DATE" }, Columns("CUSTOMERS"));
            Assert.Equal(new[] { "PRODUCT_ID NUMBER", "NAME TEXT", "CATEGORY TEXT", "UNIT_PRICE NUMBER" }, Columns("PRODUCTS"));
            Assert.Equal(new[] { "ORDER_ID NUMBER", "CUSTOMER_ID NUMBER", "ORDER_DATE DATE", "STATUS TEXT", "TOTAL_AMOUNT NUMBER" }, Columns("ORDERS"));
            Assert.Equal(new[] { "ORDER_ITEM_ID NUMBER", "ORDER_ID NUMBER", "PRODUCT_ID NUMBER", "QUANTITY NUMBER" }, Columns("ORDER_ITEMS"));
            Assert.Equal(new[] { "ORDER_ID NUMBER", "PLACED_AT TIMESTAMP_NTZ", "PLACED_AT_TZ TIMESTAMP_TZ" }, Columns(OrderTimes));
            Assert.Equal(new[]
            {
                "DAY_OFFSET NUMBER", "MONTH_OFFSET NUMBER", "HOUR_OFFSET NUMBER", "ON_DATE DATE",
                "NOON_NTZ TIMESTAMP_NTZ", "NOON_TZ TIMESTAMP_TZ", "AT_NTZ TIMESTAMP_NTZ", "AT_TZ TIMESTAMP_TZ"
            }, Columns(LiveDates));
            Assert.DoesNotContain(tables, t => t.GetValue<string>("displayName").StartsWith("INFORMATION_SCHEMA.", StringComparison.Ordinal));
        }

        // ------------------------------------------------------------------ relative date filters

        /// <summary>
        /// Every relative date filter, on a DATE and on timestamps without and with a time zone. The
        /// view's rows are placed around the session's current date and time, and say how far from it
        /// they are. (A run across midnight in the session's time zone could fail; run it again.)
        /// </summary>
        [LiveSnowflakeFact]
        public async Task Snowflake_RelativeDateFilters_SelectTheRowsAroundToday()
        {
            await SignInAsync();
            int id = await CreateConnectionAsync(Snowflake, Direct);
            var tables = await TablesAsync(id);
            var columns = ColumnNames(tables, LiveDates);
            int day = Index(columns, "DAY_OFFSET"), month = Index(columns, "MONTH_OFFSET"), hour = Index(columns, "HOUR_OFFSET");

            var all = (await RowsAsync(id, Nodes(DataTable(tables, "liv", LiveDates)), "liv"))
                .Select(r => (Day: (int)Dec(r[day]), Month: (int)Dec(r[month]), Hour: (int)Dec(r[hour]))).ToList();
            Assert.Equal(27, all.Count);

            var byDay = new (string Op, string Value, Func<(int Day, int Month, int Hour), bool> Expected)[]
            {
                ("Last7Days", null, r => r.Day is >= -7 and <= -1),
                ("Next7Days", null, r => r.Day is >= 0 and <= 6),
                ("Last90Days", null, r => r.Day is >= -90 and <= -1),
                ("Next90Days", null, r => r.Day is >= 0 and <= 89),
                ("LastNDays", "10", r => r.Day is >= -10 and <= -1),
                ("NextNDays", "10", r => r.Day is >= 0 and <= 9),
                ("ThisMonth", null, r => r.Month == 0),
                ("NextMonth", null, r => r.Month == 1),
                ("LastMonth", null, r => r.Month == -1),
            };
            var byHour = new (string Op, string Value, Func<(int Day, int Month, int Hour), bool> Expected)[]
            {
                ("Last24Hours", null, r => r.Hour is >= -24 and <= 0),
                ("Next24Hours", null, r => r.Hour is >= 0 and <= 24),
            };

            foreach (var (filters, names) in new[] { (byDay, new[] { "ON_DATE", "NOON_NTZ", "NOON_TZ" }), (byHour, new[] { "AT_NTZ", "AT_TZ" }) })
            foreach (var column in names)
            foreach (var (op, value, matches) in filters)
            {
                var rows = await RowsAsync(id, Nodes(DataTable(tables, "liv", LiveDates),
                    FilterNode("flt", "liv", Index(columns, column), op, value)), "flt");
                var expected = all.Where(matches).Select(r => r.Day).OrderBy(d => d).ToList();
                Assert.NotEmpty(expected);
                var actual = rows.Select(r => (int)Dec(r[day])).OrderBy(d => d).ToList();
                Assert.True(expected.SequenceEqual(actual),
                    $"{column} {op}: expected days [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}]");
            }
        }

        // ------------------------------------------------------------------ timestamps

        /// <summary>
        /// Orders placed at 23:30, as TIMESTAMP_NTZ and as TIMESTAMP_TZ at UTC-5 (the next day in UTC):
        /// year, month and extracted text must be those of the timestamp's own clock.
        /// </summary>
        [LiveSnowflakeTheory]
        [InlineData("PLACED_AT")]
        [InlineData("PLACED_AT_TZ")]
        public async Task Snowflake_Timestamps_SummarizeByYearAndMonth_ExtractAndFilterAsText(string column)
        {
            await SignInAsync();
            int id = await CreateConnectionAsync(Snowflake, Direct);
            var tables = await TablesAsync(id);
            var columns = ColumnNames(tables, OrderTimes);
            int key = Index(columns, "ORDER_ID"), placed = Index(columns, column);
            JsonObject Source() => DataTable(tables, "tim", OrderTimes);

            var months = await RowsAsync(id, Nodes(Source(),
                SummarizeNode("sum", "tim", new[] { (placed, ByYear), (placed, ByMonth) }, (Count, key), (Total, key))), "sum");
            Assert.Equal(
                Orders.GroupBy(o => (o.Date.Year, o.Date.Month)).OrderBy(g => g.Key).Select(g => (g.Key.Year, g.Key.Month, g.Count(), g.Sum(o => o.Id))),
                months.Select(r => ((int)Dec(r[0]), (int)Dec(r[1]), (int)Dec(r[2]), (int)Dec(r[3]))).OrderBy(r => (r.Item1, r.Item2)));

            // The cast to text uses the session's output format: by default YYYY-MM-DD HH24:MI:SS.FF3 (and TZHTZM).
            var parts = await RowsAsync(id, Nodes(Source(), ExtractNode("ext", "tim", placed, 1, 3, endPosition: 16)), "ext");
            Assert.Equal(Orders.Select(o => $"{o.Date:yyyy-MM-dd} 23:30"), parts.OrderBy(r => Dec(r[key])).Select(r => Text(r[columns.Count])));

            var march = await RowsAsync(id, Nodes(Source(), FilterNode("flt", "tim", placed, "StartsWith", "2025-03")), "flt");
            Assert.Equal(Orders.Where(o => o.Date.Month == 3).Select(o => o.Id), Ids(march, key));
        }

        // ------------------------------------------------------------------ name and text comparison

        /// <summary>
        /// Result columns named COLUMN_0 / COLUMN_1 (what the Engine's unquoted Column_n folds to)
        /// must not capture the ORDER BY, which is qualified with the node's alias.
        /// </summary>
        [LiveSnowflakeFact]
        public async Task Snowflake_OutputNamesLikeEngineAliases_DoNotCaptureTheOrder()
        {
            await SignInAsync();
            int id = await CreateConnectionAsync(Snowflake, Direct);
            var tables = await TablesAsync(id);
            var products = ColumnNames(tables, "PRODUCTS");

            var rows = await RowsAsync(id, Nodes(DataTable(tables, "pro", "PRODUCTS"),
                SortNode("srt", "pro", ("UNIT_PRICE", true)),
                SelectNode("sel", "srt", (Index(products, "NAME"), "COLUMN_1"), (Index(products, "UNIT_PRICE"), "COLUMN_0"))), "sel");
            Assert.Equal(Products.OrderBy(p => p.Price).Select(p => (p.Name, p.Price)), rows.Select(r => (Text(r[0]), Dec(r[1]))));
        }

        [LiveSnowflakeFact]
        public async Task Snowflake_CaseSensitiveFilters_CompareAsTyped()
        {
            await SignInAsync();
            int id = await CreateConnectionAsync(Snowflake, Direct);
            var tables = await TablesAsync(id);
            int country = Index(ColumnNames(tables, "CUSTOMERS"), "COUNTRY");

            foreach (var (op, value, caseSensitive, expected) in new[]
            {
                ("EqualTo", "usa", false, 5), ("EqualTo", "usa", true, 0), ("EqualTo", "USA", true, 5),
                ("StartsWith", "new", false, 1), ("StartsWith", "new", true, 0), ("StartsWith", "New", true, 1),
            })
            {
                var rows = await RowsAsync(id, Nodes(DataTable(tables, "cus", "CUSTOMERS"),
                    FilterNode("flt", "cus", country, op, value, caseSensitive)), "flt");
                Assert.True(rows.Count == expected, $"{op} {value} (case-sensitive: {caseSensitive}): expected {expected} rows, got {rows.Count}");
            }
        }
    }

    /// <summary>
    /// The Snowflake account the live tests use, from environment variables (docs/dev.md): there
    /// is no Snowflake container, so nothing has a default but the schema. Sign-in is a password,
    /// a key pair, or both (then the matrix uses the password and the key pair tests run too).
    /// </summary>
    internal static class SnowflakeLiveAccount
    {
        private const string Prefix = "QUERYTREE_SNOWFLAKE_";

        public const string Account = Prefix + "ACCOUNT", User = Prefix + "USER", PasswordVariable = Prefix + "PASSWORD",
            Warehouse = Prefix + "WAREHOUSE", Database = Prefix + "DATABASE", Schema = Prefix + "SCHEMA", Role = Prefix + "ROLE",
            // The key file's path or its PEM text (for a CI secret), and its passphrase if it has one.
            PrivateKey = Prefix + "PRIVATE_KEY", PrivateKeyPassphrase = Prefix + "PRIVATE_KEY_PASSPHRASE";

        /// <summary>The variable's value; null when unset or empty (as an undefined CI secret is). The schema defaults to PUBLIC.</summary>
        public static string Get(string variable) => Read(Environment.GetEnvironmentVariable, variable) ?? (variable == Schema ? "PUBLIC" : null);

        private static string Read(Func<string, string> environment, string variable) =>
            environment(variable) is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;

        public static string Password => Get(PasswordVariable);

        public static bool HasPrivateKey => Get(PrivateKey) != null;

        public static bool IsConfigured => Missing(Environment.GetEnvironmentVariable).Count == 0;

        /// <summary>What still has to be set before the live Snowflake tests can run (empty: ready).</summary>
        public static List<string> Missing(Func<string, string> environment)
        {
            var missing = new[] { Account, User, Warehouse, Database }.Where(v => Read(environment, v) == null).ToList();
            if (Read(environment, PasswordVariable) == null && Read(environment, PrivateKey) == null)
                missing.Add($"{PasswordVariable} or {PrivateKey}");
            return missing;
        }

        /// <summary>The configured private key, decrypted.</summary>
        public static RSA LoadPrivateKey()
        {
            string key = Get(PrivateKey) ?? throw new InvalidOperationException($"{PrivateKey} is not set");
            if (!key.Contains("-----BEGIN", StringComparison.Ordinal)) key = System.IO.File.ReadAllText(key);

            if (!SnowflakeKeyPair.TryParse(key, Get(PrivateKeyPassphrase), out var pair, out _, out string message))
                throw new InvalidOperationException($"{PrivateKey}: {message}");
            var rsa = RSA.Create();
            if (pair.Passphrase != null) rsa.ImportFromEncryptedPem(pair.PrivateKey, pair.Passphrase);
            else rsa.ImportFromPem(pair.PrivateKey);
            return rsa;
        }

        /// <summary>Why the live Snowflake tests can't run now; null when they can.</summary>
        public static string SkipReason(bool needsKeyPair)
        {
            const string variable = LiveDatabaseTheoryAttribute.Variable;
            string selection = Environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrWhiteSpace(selection)
                || !RealDatabaseMatrixApiTests.Targets(selection, snowflakeConfigured: true).Any(t => t.Type == RealDatabaseMatrixApiTests.Snowflake))
                return $"Needs a Snowflake account: set {variable}=snowflake and {Prefix}* (see docs/dev.md).";

            var missing = Missing(Environment.GetEnvironmentVariable);
            if (missing.Count > 0) return $"Needs a Snowflake account: set {string.Join(", ", missing)} (see docs/dev.md).";
            return needsKeyPair && !HasPrivateKey ? $"Needs a Snowflake key pair: set {PrivateKey} (see docs/dev.md)." : null;
        }
    }

    /// <summary>A fact that only runs when the live tests select Snowflake and its account is configured.</summary>
    public sealed class LiveSnowflakeFactAttribute : FactAttribute
    {
        /// <summary>Also needs a private key (<c>QUERYTREE_SNOWFLAKE_PRIVATE_KEY</c>).</summary>
        public bool NeedsKeyPair { get; set; }

        public override string Skip
        {
            get => base.Skip ?? SnowflakeLiveAccount.SkipReason(NeedsKeyPair);
            set => base.Skip = value;
        }
    }

    /// <summary>The theory form of <see cref="LiveSnowflakeFactAttribute"/>.</summary>
    public sealed class LiveSnowflakeTheoryAttribute : TheoryAttribute
    {
        /// <summary>Also needs a private key (<c>QUERYTREE_SNOWFLAKE_PRIVATE_KEY</c>).</summary>
        public bool NeedsKeyPair { get; set; }

        public override string Skip
        {
            get => base.Skip ?? SnowflakeLiveAccount.SkipReason(NeedsKeyPair);
            set => base.Skip = value;
        }
    }

    /// <summary>Which targets the live tests pick (no database needed).</summary>
    public class LiveDatabaseTargetsTests
    {
        private static string[] Names(string selection, bool snowflakeConfigured) =>
            RealDatabaseMatrixApiTests.Targets(selection, snowflakeConfigured)
                .Select(t => t.Transport == RealDatabaseMatrixApiTests.Direct ? t.Type : $"{t.Type}-{t.Transport}").ToArray();

        [Theory]
        [InlineData("snowflake", true, "snowflake")]
        [InlineData(" Snowflake ,mysql", true, "mysql,snowflake")]
        [InlineData("snowflake", false, "")]
        [InlineData("snowflake,mysql", false, "mysql")]
        [InlineData("direct", true, "sqlserver,postgresql,mysql")] // the compose databases only
        [InlineData("mysql-ssh", true, "mysql-ssh-password,mysql-ssh-key")]
        public void Targets_IncludeSnowflakeOnlyWhenSelectedAndConfigured(string selection, bool configured, string expected)
        {
            Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), Names(selection, configured));
        }

        [Fact]
        public void All_AddsSnowflakeWhenItsAccountIsConfigured()
        {
            Assert.DoesNotContain("snowflake", Names("all", snowflakeConfigured: false));
            Assert.Equal(Names("all", snowflakeConfigured: false).Append("snowflake"), Names("all", snowflakeConfigured: true));
        }

        [Fact]
        public void SnowflakeAccount_NeedsTheAccountFieldsAndAPasswordOrAKey()
        {
            var environment = new Dictionary<string, string>();
            List<string> Missing() => SnowflakeLiveAccount.Missing(name => environment.GetValueOrDefault(name));

            Assert.Equal(5, Missing().Count);
            foreach (var name in new[] { "ACCOUNT", "USER", "WAREHOUSE", "DATABASE" }) environment["QUERYTREE_SNOWFLAKE_" + name] = "x";
            Assert.Equal(new[] { "QUERYTREE_SNOWFLAKE_PASSWORD or QUERYTREE_SNOWFLAKE_PRIVATE_KEY" }, Missing());

            environment["QUERYTREE_SNOWFLAKE_PRIVATE_KEY"] = "rsa_key.p8";
            Assert.Empty(Missing());
            environment["QUERYTREE_SNOWFLAKE_PRIVATE_KEY"] = ""; // an undefined CI secret
            Assert.Single(Missing());
            environment["QUERYTREE_SNOWFLAKE_PASSWORD"] = "secret";
            Assert.Empty(Missing());
        }
    }
}
