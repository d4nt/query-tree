using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using QueryTree.Enums;
using QueryTree.Managers;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// How DbManager links columns to the tables they reference by name, and when it re-reads a
    /// cached schema. No user database needed; the introspection SQL itself is covered by
    /// RealDatabaseMatrixApiTests.
    /// </summary>
    public class DbModelIntrospectionTests
    {
        private static readonly Tuple<DbColumnReference, DbColumnReference>[] NoKeys = Array.Empty<Tuple<DbColumnReference, DbColumnReference>>();

        private static DbTable Table(string schema, string name, params string[] columns)
        {
            var table = new DbTable { Schema = schema, Name = name, DisplayName = name };
            table.Columns.AddRange(columns.Select(c => new QueryTree.Models.DbColumn { Table = table, Name = c, IsPrimaryKey = c == "id" }));
            return table;
        }

        private static DbModel Model(params DbTable[] tables)
        {
            var model = new DbModel();
            model.Tables.AddRange(tables);
            return model;
        }

        private static QueryTree.Models.DbColumn Column(DbTable table, string name) => table.Columns.Single(c => c.Name == name);

        [Theory]
        [InlineData("users_id")]
        [InlineData("usersid")]
        [InlineData("Users_ID")]
        public void ImpliedKey_ReferencesTheFirstColumnOfTheNamedTable(string column)
        {
            var users = Table("public", "Users", "id", "name");
            var orders = Table("public", "orders", "id", column);

            DbManager.ApplyForeignKeys(Model(orders, users), NoKeys);

            Assert.Same(users.Columns[0], Column(orders, column).Parent);
        }

        [Fact]
        public void ImpliedKey_StaysInItsSchema_AndNeverReplacesADeclaredKey()
        {
            var users = Table("a", "users", "id");
            var people = Table("a", "people", "id");
            var orders = Table("a", "orders", "id", "users_id");
            var other = Table("b", "orders", "id", "users_id");
            var declared = Tuple.Create(new DbColumnReference("a", "orders", "users_id"), new DbColumnReference("a", "people", "id"));

            DbManager.ApplyForeignKeys(Model(users, people, orders, other), new[] { declared });

            Assert.Same(people.Columns[0], Column(orders, "users_id").Parent);
            Assert.Null(Column(other, "users_id").Parent);
        }

        /// <summary>
        /// The rule as it was first written (every column against every table), which the lookup
        /// must agree with, including names that match two tables ("x_id": "x" or "x_").
        /// </summary>
        [Fact]
        public void ImpliedKeys_MatchAComparisonOfEveryColumnWithEveryTable()
        {
            var random = new Random(20261224);
            var names = new[] { "x", "X", "x_", "x_id", "xid", "id", "_", "y", "Y_", "", "i", "d" };
            int linked = 0;
            for (int round = 0; round < 300; round++)
            {
                var tables = Enumerable.Range(0, random.Next(1, 9)).Select(_ => Table(
                    new[] { null, "s1", "s2" }[random.Next(3)],
                    names[random.Next(names.Length)],
                    Enumerable.Range(0, random.Next(1, 5))
                        .Select(_ => names[random.Next(names.Length)] + new[] { "", "id", "_id", "_ID" }[random.Next(4)])
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray()))
                    .DistinctBy(t => (t.Schema, t.Name.ToLower())).ToArray();
                var model = Model(tables);

                DbManager.ApplyForeignKeys(model, NoKeys);

                foreach (var column in model.Tables.SelectMany(t => t.Columns))
                {
                    var expected = column.IsPrimaryKey ? null : model.Tables.FirstOrDefault(t => t.Schema == column.Table.Schema &&
                        (t.Name.ToLower() + "_id" == column.Name.ToLower() || t.Name.ToLower() + "id" == column.Name.ToLower()));
                    Assert.Same(expected?.Columns[0], column.Parent);
                    if (expected != null) linked++;
                }
            }
            Assert.True(linked > 100, $"only {linked} links: the generated names don't exercise the rule");
        }

        /// <summary>The key of the column lookup must hash on every part: one hash per schema made it quadratic.</summary>
        [Fact]
        public void ColumnReferences_OfOneSchema_HaveDifferentHashes_AndIgnoreCase()
        {
            var hashes = Enumerable.Range(0, 1000).Select(i => new DbColumnReference("public", "t" + i / 10, "c" + i % 10).GetHashCode()).Distinct().Count();

            Assert.True(hashes > 900, $"{hashes} different hashes for 1000 columns");
            Assert.Equal(new DbColumnReference("Public", "Orders", "ID"), new DbColumnReference("public", "orders", "id"));
        }

        // ------------------------------------------------------------------ cache

        /// <summary>Opens an empty SQLite database, on which the introspection SQL fails: only a cached schema can be returned.</summary>
        private sealed class CacheOnlyDbManager : DbManager
        {
            public CacheOnlyDbManager(IMemoryCache cache)
                : base(null, cache, new ConfigurationBuilder().Build(), NullLoggerFactory.Instance) { }

            public override bool TryUseDbConnection(DatabaseConnection connection, Action<DbConnection> action, out string error)
            {
                using var conn = new SqliteConnection("Data Source=:memory:");
                conn.Open();
                try
                {
                    action(conn);
                    error = null;
                    return true;
                }
                catch (SqliteException e)
                {
                    error = e.Message;
                    return false;
                }
            }
        }

        private static DatabaseConnection Connection() => new DatabaseConnection
        {
            DatabaseConnectionID = 7, Type = DatabaseType.PostgreSQL, Name = "Sales", Server = "db", Port = 5432,
            Username = "report", DatabaseName = "sales", UseSsh = true, SshServer = "bastion", SshPort = 22
        };

        private static DbModel Reload(Action<DatabaseConnection> edit, out DbModel cached)
        {
            using var cache = new MemoryCache(new MemoryCacheOptions());
            cached = Model(Table("public", "orders", "id"));
            cache.Set(DbManager.DbModelCacheKey.For(Connection()), cached);

            // A later request loads the connection from the data store again.
            var connection = Connection();
            edit(connection);
            return new CacheOnlyDbManager(cache).GetDbModel(connection);
        }

        [Fact]
        public void CachedSchema_IsKeptWhenAnEditCannotChangeIt()
        {
            var model = Reload(c =>
            {
                c.Name = "Renamed";
                c.Description = "New text";
                c.SshHostKeyFingerprint = "SHA256:abc"; // recorded on first use
            }, out var cached);

            Assert.Same(cached, model);
        }

        public static IEnumerable<object[]> SchemaChangingEdits() => new (string, Action<DatabaseConnection>)[]
        {
            ("another connection", c => c.DatabaseConnectionID = 8),
            ("type", c => c.Type = DatabaseType.SQLServer),
            ("server", c => c.Server = "db2"),
            ("port", c => c.Port = 5433),
            ("database", c => c.DatabaseName = "archive"),
            ("user", c => c.Username = "admin"),
            ("ssh off", c => c.UseSsh = false),
            ("ssh server", c => c.SshServer = "bastion2"),
            ("ssh port", c => c.SshPort = 2222),
        }.Select(e => new object[] { e.Item1, e.Item2 });

        [Theory]
        [MemberData(nameof(SchemaChangingEdits), DisableDiscoveryEnumeration = true)]
        public void CachedSchema_IsNotUsedAfterAnEditThatCanChangeIt(string what, Action<DatabaseConnection> edit)
        {
            Assert.True(Reload(edit, out _) == null, $"the old schema was served after changing: {what}");
        }

        [Fact]
        public void CachedSnowflakeSchema_DependsOnItsAccountSettings()
        {
            static DatabaseConnection Snowflake(string role = "REPORTER", string warehouse = "WH", string schema = "PUBLIC") => new DatabaseConnection
            {
                DatabaseConnectionID = 7, Type = DatabaseType.Snowflake, Account = "org-acc", Warehouse = warehouse, SchemaName = schema, Role = role
            };
            var key = DbManager.DbModelCacheKey.For(Snowflake());

            Assert.Equal(key, DbManager.DbModelCacheKey.For(Snowflake()));
            Assert.NotEqual(key, DbManager.DbModelCacheKey.For(Snowflake(role: "ADMIN")));
            Assert.NotEqual(key, DbManager.DbModelCacheKey.For(Snowflake(schema: "OTHER")));
        }
    }
}
