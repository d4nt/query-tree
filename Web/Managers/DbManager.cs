using MySql.Data.MySqlClient;
using Npgsql;
using QueryTree.Models;
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using System.Linq;
using Microsoft.Extensions.Caching.Memory;
using QueryTree.Enums;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Snowflake.Data.Client;


namespace QueryTree.Managers
{
    public class DbManager
    {
        private IPasswordManager _passwordManager;
        private IMemoryCache _cache;
        private IConfiguration _config;
        private readonly ILogger _logger;
        private readonly IServiceScopeFactory _scopeFactory;

        /// <param name="scopeFactory">Used to record a connection's SSH host key on first use
        /// (trust on first use); without it the key is only set on the in-memory connection.</param>
        public DbManager(IPasswordManager passwordManager, IMemoryCache cache, IConfiguration config, ILoggerFactory loggerFactory, IServiceScopeFactory scopeFactory = null)
        {
            _passwordManager = passwordManager;
            _cache = cache;
            _config = config;
            _logger = loggerFactory.CreateLogger<DbManager>();
            _scopeFactory = scopeFactory;
        }

        private DbTable GetDbTable(DatabaseType type, DbConnection conn, int connectionId, string databaseName, string tableName)
        {
            string key = string.Format("DbTable:{0}:{1}", connectionId, tableName);
            DbTable existingDbTable = null;

            if (_cache.TryGetValue(key, out existingDbTable))
            {
                if (existingDbTable != null)
                {
                    return existingDbTable;
                }
            }

            DbTable result = new DbTable
            {
                Name = tableName
            };

            DbCommand cmd = null;
            switch (type)
            {
                case DatabaseType.MySQL:
                    {
                        string sql = "SELECT COLUMN_NAME, DATA_TYPE"
                            + " FROM INFORMATION_SCHEMA.COLUMNS"
                            + " WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = @table";
                        cmd = CreateCommand(type, conn, sql);
                        cmd.Parameters.Add(new MySqlParameter("@schema", databaseName));
                        cmd.Parameters.Add(new MySqlParameter("@table", tableName));
                    }
                    break;
                case DatabaseType.PostgreSQL:
                    {
                        var tableNameParts = tableName.Split('.');
                        string schema, table;
                        if (tableNameParts.Length == 1)
                        {
                            schema = "public";
                            table = tableNameParts.First();
                        }
                        else
                        {
                            schema = tableNameParts.First();
                            table = tableNameParts.Last();
                        }

                        string sql = "SELECT COLUMN_NAME, DATA_TYPE"
                            + " FROM INFORMATION_SCHEMA.COLUMNS"
                            + " WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = @table";
                        cmd = CreateCommand(type, conn, sql);
                        cmd.Parameters.Add(new NpgsqlParameter("@schema", schema));
                        cmd.Parameters.Add(new NpgsqlParameter("@table", table));
                    }
                    break;
                case DatabaseType.SQLServer:
                    {
                        var tableNameParts = tableName.Split('.');
                        string schema, table;
                        if (tableNameParts.Length == 1)
                        {
                            schema = "dbo";
                            table = tableNameParts.First();
                        }
                        else
                        {
                            schema = tableNameParts.First();
                            table = tableNameParts.Last();
                        }

                        string sql = "SELECT COLUMN_NAME, DATA_TYPE"
                            + " FROM INFORMATION_SCHEMA.COLUMNS"
                            + " WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = @table";
                        cmd = CreateCommand(type, conn, sql);
                        cmd.Parameters.Add(new SqlParameter("@schema", schema));
                        cmd.Parameters.Add(new SqlParameter("@table", table));
                    }
                    break;
            }

            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    result.Columns.Add(new QueryTree.Models.DbColumn
                    {
                        Name = reader.GetString(0),
                        DataType = reader.GetString(1)
                    });
                }
            }

            _cache.Set(key, result, DateTime.Now.AddHours(1));

            return result;
        }

        /// <summary>Schema (tables, columns, keys) of a connection's database; null when it can't be reached. Virtual for tests.</summary>
        public virtual DbModel GetDbModel(DatabaseConnection connection)
        {
            DbModel result = null;
            string error = null;
            TryUseDbConnection(connection, (dbConn) =>
            {
                result = GetDbModel(connection.Type, dbConn, connection.DatabaseConnectionID, connection.DatabaseName);
            }, out error);
            return result;
        }

        private DbModel GetDbModel(DatabaseType type, DbConnection conn, int connectionId, string databaseName)
        {
            string key = string.Format("DbTables:{0}", connectionId);
            DbModel existingDbTable = null;

            if (_cache.TryGetValue(key, out existingDbTable))
            {
                if (existingDbTable != null)
                {
                    return existingDbTable;
                }
            }

            if (type == DatabaseType.Snowflake)
            {
                var snowflakeModel = GetSnowflakeDbModel(conn, databaseName);
                _cache.Set(key, snowflakeModel, DateTime.Now.AddHours(1));
                return snowflakeModel;
            }

            DbCommand cmd = null;
            switch (type)
            {
                case DatabaseType.MySQL:
                    {
                        string sql = "SELECT NULL AS TABLE_SCHEMA, C.TABLE_NAME, C.COLUMN_NAME, C.DATA_TYPE, CASE WHEN PK.COLUMN_NAME IS NOT NULL THEN true ELSE false END AS PRIMARY_KEY "
                            + "FROM INFORMATION_SCHEMA.COLUMNS AS C "
                            + "LEFT JOIN ( "
                            + "            SELECT KU.TABLE_CATALOG, KU.TABLE_SCHEMA, KU.TABLE_NAME, KU.COLUMN_NAME "
                            + "            FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS AS TC "
                            + "            INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS KU "
                            + "                ON TC.CONSTRAINT_TYPE = 'PRIMARY KEY' "
                            + "                   AND TC.CONSTRAINT_CATALOG = KU.CONSTRAINT_CATALOG "
                            + "                   AND TC.TABLE_SCHEMA = KU.TABLE_SCHEMA "
                            + "                   AND TC.TABLE_NAME = KU.TABLE_NAME "
                            + "                   AND TC.CONSTRAINT_NAME = KU.CONSTRAINT_NAME "
                            + "         )  AS PK "
                            + "         ON C.TABLE_CATALOG = PK.TABLE_CATALOG "
                            + "            AND C.TABLE_SCHEMA = PK.TABLE_SCHEMA "
                            + "            AND C.TABLE_NAME = PK.TABLE_NAME "
                            + "            AND C.COLUMN_NAME = PK.COLUMN_NAME "
                            + "WHERE C.TABLE_SCHEMA = @schema "
                            + "ORDER BY C.TABLE_NAME, COLUMN_NAME;";
                        cmd = CreateCommand(type, conn, sql);
                        cmd.Parameters.Add(new MySqlParameter("@schema", databaseName));
                    }
                    break;
                case DatabaseType.PostgreSQL:
                    {
                        string sql = "SELECT C.TABLE_SCHEMA, C.TABLE_NAME, C.COLUMN_NAME, C.DATA_TYPE, CAST(CASE WHEN PK.COLUMN_NAME IS NOT NULL THEN 1 ELSE 0 END AS BIT) AS PRIMARY_KEY "
                            + "FROM INFORMATION_SCHEMA.COLUMNS AS C "
                            + "LEFT JOIN ( "
                            + "            SELECT KU.TABLE_CATALOG, KU.TABLE_SCHEMA, KU.TABLE_NAME, KU.COLUMN_NAME "
                            + "            FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS AS TC "
                            + "            INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS KU "
                            + "                ON TC.CONSTRAINT_TYPE = 'PRIMARY KEY' "
                            // Constraint names are only unique within a schema: without the
                            // schema and table, a name reused in another schema (PostgreSQL's
                            // default "<table>_pkey" for two tables called "customers") doubled
                            // the key's columns and the whole schema failed to load.
                            + "                    AND TC.CONSTRAINT_SCHEMA = KU.CONSTRAINT_SCHEMA "
                            + "                    AND TC.CONSTRAINT_NAME = KU.CONSTRAINT_NAME "
                            + "                    AND TC.TABLE_SCHEMA = KU.TABLE_SCHEMA "
                            + "                    AND TC.TABLE_NAME = KU.TABLE_NAME "
                            + "         )  AS PK "
                            + "         ON C.TABLE_CATALOG = PK.TABLE_CATALOG "
                            + "            AND C.TABLE_SCHEMA = PK.TABLE_SCHEMA "
                            + "            AND C.TABLE_NAME = PK.TABLE_NAME "
                            + "            AND C.COLUMN_NAME = PK.COLUMN_NAME "
                            + "WHERE C.TABLE_SCHEMA <> 'information_schema' AND C.TABLE_SCHEMA <> 'pg_catalog' "
                            + "ORDER BY C.TABLE_SCHEMA, C.TABLE_NAME, C.COLUMN_NAME;";
                        cmd = CreateCommand(type, conn, sql);
                    }
                    break;
                case DatabaseType.SQLServer:
                    {
                        string sql = "SELECT C.TABLE_SCHEMA, C.TABLE_NAME, C.COLUMN_NAME, C.DATA_TYPE, CAST(CASE WHEN PK.COLUMN_NAME IS NOT NULL THEN 1 ELSE 0 END AS BIT) AS PRIMARY_KEY "
                            + "FROM INFORMATION_SCHEMA.COLUMNS AS C "
                            + "LEFT JOIN ( "
                            + "            SELECT KU.TABLE_CATALOG, KU.TABLE_SCHEMA, KU.TABLE_NAME, KU.COLUMN_NAME "
                            + "            FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS AS TC "
                            + "            INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS KU "
                            + "                ON TC.CONSTRAINT_TYPE = 'PRIMARY KEY' "
                            // Constraint names are only unique within a schema: without the
                            // schema and table, a name reused in another schema (PostgreSQL's
                            // default "<table>_pkey" for two tables called "customers") doubled
                            // the key's columns and the whole schema failed to load.
                            + "                    AND TC.CONSTRAINT_SCHEMA = KU.CONSTRAINT_SCHEMA "
                            + "                    AND TC.CONSTRAINT_NAME = KU.CONSTRAINT_NAME "
                            + "                    AND TC.TABLE_SCHEMA = KU.TABLE_SCHEMA "
                            + "                    AND TC.TABLE_NAME = KU.TABLE_NAME "
                            + "         )  AS PK "
                            + "         ON C.TABLE_CATALOG = PK.TABLE_CATALOG "
                            + "            AND C.TABLE_SCHEMA = PK.TABLE_SCHEMA "
                            + "            AND C.TABLE_NAME = PK.TABLE_NAME "
                            + "            AND C.COLUMN_NAME = PK.COLUMN_NAME "
                            + "WHERE C.TABLE_SCHEMA <> 'sys' AND C.TABLE_NAME <> '__MigrationHistory' "
                            + "ORDER BY C.TABLE_SCHEMA, C.TABLE_NAME, PK.COLUMN_NAME DESC, C.COLUMN_NAME ";
                        cmd = CreateCommand(type, conn, sql);
                    }
                    break;
            }


            DbModel result = new DbModel
            {
                Name = databaseName
            };

            DbTable currentTable = null;
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    string schema = reader.IsDBNull(0) ? (string)null : reader.GetString(0);
                    string tableName = reader.IsDBNull(1) ? (string)null : reader.GetString(1);
                    if (currentTable == null || (currentTable.Name != tableName || currentTable.Schema != schema))
                    {
                        currentTable = new DbTable
                        {
                            Schema = schema,
                            Name = tableName,
                        };

                        switch (type)
                        {
                            case DatabaseType.MySQL:
                                {
                                    currentTable.DisplayName = currentTable.Name;
                                }
                                break;
                            case DatabaseType.PostgreSQL:
                                {
                                    if (currentTable.Schema == null || currentTable.Schema == "public")
                                    {
                                        currentTable.DisplayName = currentTable.Name;
                                    }
                                    else
                                    {
                                        currentTable.DisplayName = currentTable.Schema + "." + currentTable.Name;
                                    }
                                }
                                break;
                            case DatabaseType.SQLServer:
                                {
                                    if (currentTable.Schema == null || currentTable.Schema == "dbo")
                                    {
                                        currentTable.DisplayName = currentTable.Name;
                                    }
                                    else
                                    {
                                        currentTable.DisplayName = currentTable.Schema + "." + currentTable.Name;
                                    }
                                }
                                break;
                        }

                        result.Tables.Add(currentTable);
                    }

                    if (tableName == currentTable.Name) 
                    {
                        currentTable.Columns.Add(new QueryTree.Models.DbColumn
                        {
                            Table = currentTable,
                            Name = reader.IsDBNull(2) ? (string)null : reader.GetString(2),
                            DataType = reader.IsDBNull(3) ? (string)null : reader.GetString(3),
                            IsPrimaryKey = reader.GetBoolean(4)
                        });
                    }
                }
            }

            SetDbForeignKeys(result, type, conn, connectionId, databaseName);

            _cache.Set(key, result, DateTime.Now.AddHours(1));

            return result;
        }

        private static void SetDbForeignKeys(DbModel dbModel, DatabaseType type, DbConnection conn, int connectionId, string databaseName)
        {
            DbCommand cmd = null;
            switch (type)
            {
                case DatabaseType.MySQL:
                    {
                        string sql = "SELECT NULL AS CHILD_TABLE_SCHEMA, "
                            + "    C.TABLE_NAME AS CHILD_TABLE_NAME, "
                            + "    C.COLUMN_NAME AS CHILD_COLUMN_NAME, "
                            + "    NULL AS PARENT_TABLE_SCHEMA, "
                            + "    P.TABLE_NAME AS PARENT_TABLE_NAME, "
                            + "    P.COLUMN_NAME AS PARENT_COLUMN_NAME "
                            + "FROM INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS AS RC "
                            + "INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS C "
                            + "    ON C.CONSTRAINT_CATALOG = RC.CONSTRAINT_CATALOG "
                            + "        AND C.CONSTRAINT_SCHEMA = RC.CONSTRAINT_SCHEMA "
                            + "        AND C.TABLE_NAME = RC.TABLE_NAME "
                            + "        AND C.CONSTRAINT_NAME = RC.CONSTRAINT_NAME "
                            + "INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS P "
                            + "    ON P.CONSTRAINT_CATALOG = RC.UNIQUE_CONSTRAINT_CATALOG "
                            + "        AND P.CONSTRAINT_SCHEMA = RC.UNIQUE_CONSTRAINT_SCHEMA "
                            + "        AND P.TABLE_NAME = RC.REFERENCED_TABLE_NAME "
                            + "        AND P.CONSTRAINT_NAME = RC.UNIQUE_CONSTRAINT_NAME "
                            + "        AND P.ORDINAL_POSITION = C.ORDINAL_POSITION "
                            + "WHERE C.TABLE_SCHEMA = @schema;";
                        cmd = CreateCommand(type, conn, sql);
                        cmd.Parameters.Add(new MySqlParameter("@schema", databaseName));
                    }
                    break;
                case DatabaseType.PostgreSQL:
                    {
                        string sql = "SELECT C.TABLE_SCHEMA AS CHILD_TABLE_SCHEMA, "
                               + "    C.TABLE_NAME AS CHILD_TABLE_NAME, "
                               + "    C.COLUMN_NAME AS CHILD_COLUMN_NAME, "
                               + "    P.TABLE_SCHEMA AS PARENT_TABLE_SCHEMA, "
                               + "    P.TABLE_NAME AS PARENT_TABLE_NAME, "
                               + "    P.COLUMN_NAME AS PARENT_COLUMN_NAME "
                               + "FROM INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS AS RC "
                               + "INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS C "
                               + "    ON C.CONSTRAINT_CATALOG = RC.CONSTRAINT_CATALOG "
                               + "        AND C.CONSTRAINT_SCHEMA = RC.CONSTRAINT_SCHEMA "
                               + "        AND C.CONSTRAINT_NAME = RC.CONSTRAINT_NAME "
                               + "INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS P "
                               + "    ON P.CONSTRAINT_CATALOG = RC.UNIQUE_CONSTRAINT_CATALOG "
                               + "        AND P.CONSTRAINT_SCHEMA = RC.UNIQUE_CONSTRAINT_SCHEMA "
                               + "        AND P.CONSTRAINT_NAME = RC.UNIQUE_CONSTRAINT_NAME "
                               + "        AND P.ORDINAL_POSITION = C.ORDINAL_POSITION "
                               + "WHERE C.TABLE_SCHEMA <> 'sys' AND P.TABLE_SCHEMA <> 'sys';";
                        cmd = CreateCommand(type, conn, sql);
                    }
                    break;
                case DatabaseType.SQLServer:
                    {
                        string sql = "SELECT C.TABLE_SCHEMA AS CHILD_TABLE_SCHEMA, " 
                            + "    C.TABLE_NAME AS CHILD_TABLE_NAME, "
                            + "    C.COLUMN_NAME AS CHILD_COLUMN_NAME, "
                            + "    P.TABLE_SCHEMA AS PARENT_TABLE_SCHEMA, "
                            + "    P.TABLE_NAME AS PARENT_TABLE_NAME, "
                            + "    P.COLUMN_NAME AS PARENT_COLUMN_NAME "
                            + "FROM INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS AS RC "
                            + "INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS C "
                            + "    ON C.CONSTRAINT_CATALOG = RC.CONSTRAINT_CATALOG "
                            + "        AND C.CONSTRAINT_SCHEMA = RC.CONSTRAINT_SCHEMA "
                            + "        AND C.CONSTRAINT_NAME = RC.CONSTRAINT_NAME "
                            + "INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS P "
                            + "    ON P.CONSTRAINT_CATALOG = RC.UNIQUE_CONSTRAINT_CATALOG "
                            + "        AND P.CONSTRAINT_SCHEMA = RC.UNIQUE_CONSTRAINT_SCHEMA "
                            + "        AND P.CONSTRAINT_NAME = RC.UNIQUE_CONSTRAINT_NAME "
                            + "        AND P.ORDINAL_POSITION = C.ORDINAL_POSITION "
                            + "WHERE C.TABLE_SCHEMA <> 'sys' AND P.TABLE_SCHEMA <> 'sys';";
                        cmd = CreateCommand(type, conn, sql);
                    }
                    break;
            }


            var fkData = new List<Tuple<DbColumnReference, DbColumnReference>>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var child = new DbColumnReference(reader.IsDBNull(0) ? (string)null : reader.GetString(0), reader.IsDBNull(1) ? (string)null : reader.GetString(1), reader.IsDBNull(2) ? (string)null : reader.GetString(2));
                    var parent = new DbColumnReference(reader.IsDBNull(3) ? (string)null : reader.GetString(3), reader.IsDBNull(4) ? (string)null : reader.GetString(4), reader.IsDBNull(5) ? (string)null : reader.GetString(5));
                    fkData.Add(new Tuple<DbColumnReference, DbColumnReference>(child, parent));
                }
            }

            ApplyForeignKeys(dbModel, fkData);
        }

        /// <summary>
        /// Links each child column of <paramref name="fkData"/> (child, parent) to its parent column
        /// when both are in <paramref name="dbModel"/>, then guesses the rest by name: a column
        /// <c>&lt;table&gt;_id</c> / <c>&lt;table&gt;id</c> references that table's first column
        /// (same schema).
        /// </summary>
        private static void ApplyForeignKeys(DbModel dbModel, IEnumerable<Tuple<DbColumnReference, DbColumnReference>> fkData)
        {
            var columnLookup = dbModel.Tables.SelectMany(t => t.Columns)
                                      .Select(c => c as Models.DbColumn)
                                      .ToDictionary(c => new DbColumnReference(c.Table.Schema, c.Table.Name, c.Name));

            foreach(var fk in fkData)
            {
                if (columnLookup.ContainsKey(fk.Item1) && columnLookup.ContainsKey(fk.Item2))
                {
                    var childColumn = columnLookup[fk.Item1];

                    childColumn.Parent = columnLookup[fk.Item2];
                }
            }

            foreach (var table in dbModel.Tables)
            {
                foreach (var column in table.Columns.Select(c => c as Models.DbColumn))
                {
                    DbTable dbTable = null;
                    if (column.IsPrimaryKey == false && column.Parent == null)
                    {
                        dbTable = dbModel.Tables.FirstOrDefault(t => 
                            t.Schema == table.Schema &&
                            ((t.Name.ToLower() + "_id") == column.Name.ToLower() ||
                             (t.Name.ToLower() + "id") == column.Name.ToLower()));
                     
                        if (dbTable != null)
                        {
                            column.Parent = dbTable.Columns[0] as Models.DbColumn;
                        }
                    }
                }
            }
        }

        // ------------------------------------------------------------------ Snowflake introspection

        /// <summary>
        /// Columns of every table and view in the session's database (all schemas but
        /// INFORMATION_SCHEMA), in a stable order: schema, table, then the columns' declared
        /// order (<c>ORDINAL_POSITION</c>). Node settings address columns by index, so the order
        /// must not change between loads (AGENTS.md); adding a column only appends to its table.
        /// </summary>
        internal const string SnowflakeColumnsSql =
            "SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE, ORDINAL_POSITION "
            + "FROM INFORMATION_SCHEMA.COLUMNS "
            + "WHERE TABLE_SCHEMA <> 'INFORMATION_SCHEMA' "
            + "ORDER BY TABLE_SCHEMA, TABLE_NAME, ORDINAL_POSITION";

        /// <summary>
        /// Snowflake's INFORMATION_SCHEMA has no KEY_COLUMN_USAGE: declared (informational) keys
        /// come from SHOW commands, for the session's database (no name in the SQL text).
        /// </summary>
        internal const string SnowflakePrimaryKeysSql = "SHOW PRIMARY KEYS IN DATABASE";
        internal const string SnowflakeImportedKeysSql = "SHOW IMPORTED KEYS IN DATABASE";

        private DbModel GetSnowflakeDbModel(DbConnection conn, string databaseName)
        {
            string currentSchema;
            using (var cmd = CreateCommand(DatabaseType.Snowflake, conn, "SELECT CURRENT_SCHEMA()"))
            {
                var value = cmd.ExecuteScalar();
                currentSchema = value == null || value == DBNull.Value ? null : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            // Each result is read in full before the next command runs.
            System.Data.DataTable columns;
            using (var cmd = CreateCommand(DatabaseType.Snowflake, conn, SnowflakeColumnsSql))
            using (var reader = cmd.ExecuteReader())
            {
                columns = Buffer(reader);
            }
            var primaryKeys = TryReadSnowflakeKeys(conn, SnowflakePrimaryKeysSql);
            var importedKeys = TryReadSnowflakeKeys(conn, SnowflakeImportedKeysSql);

            using var columnsReader = columns.CreateDataReader();
            using var primaryKeysReader = primaryKeys?.CreateDataReader();
            using var importedKeysReader = importedKeys?.CreateDataReader();
            return ReadSnowflakeModel(databaseName, currentSchema, columnsReader, primaryKeysReader, importedKeysReader);
        }

        /// <summary>
        /// Keys are informational in Snowflake (and SHOW needs privileges a reporting role may
        /// lack): when they can't be read the tables are still listed, with joins guessed by name.
        /// </summary>
        private System.Data.DataTable TryReadSnowflakeKeys(DbConnection conn, string sql)
        {
            try
            {
                using var cmd = CreateCommand(DatabaseType.Snowflake, conn, sql);
                using var reader = cmd.ExecuteReader();
                return Buffer(reader);
            }
            catch (Exception e)
            {
                _logger.LogWarning(e, "Could not read Snowflake keys ({Sql}); continuing without them", sql);
                return null;
            }
        }

        /// <summary>A reader's rows, kept in memory (every column as object, named as the reader names it).</summary>
        private static System.Data.DataTable Buffer(DbDataReader reader)
        {
            var table = new System.Data.DataTable();
            for (int i = 0; i < reader.FieldCount; i++)
                table.Columns.Add(reader.GetName(i), typeof(object));
            var values = new object[reader.FieldCount];
            while (reader.Read())
            {
                reader.GetValues(values);
                table.Rows.Add(values);
            }
            return table;
        }

        /// <summary>
        /// Builds the database model from Snowflake's introspection results (readers as returned by
        /// <see cref="SnowflakeColumnsSql"/>, <see cref="SnowflakePrimaryKeysSql"/> and
        /// <see cref="SnowflakeImportedKeysSql"/>; the key readers may be null). Tables in
        /// <paramref name="currentSchema"/> (the connection's schema) are shown by name alone,
        /// others as <c>SCHEMA.TABLE</c>, both as introspected (the Engine quotes each part).
        /// Rows are sorted here too, so the column order doesn't depend on the server's collation.
        /// </summary>
        internal static DbModel ReadSnowflakeModel(string databaseName, string currentSchema, DbDataReader columns, DbDataReader primaryKeys, DbDataReader importedKeys)
        {
            var rows = new List<(string Schema, string Table, string Column, string DataType, long Ordinal)>();
            while (columns.Read())
            {
                rows.Add((
                    columns.IsDBNull(0) ? null : columns.GetString(0),
                    columns.IsDBNull(1) ? null : columns.GetString(1),
                    columns.IsDBNull(2) ? null : columns.GetString(2),
                    columns.IsDBNull(3) ? null : columns.GetString(3),
                    columns.IsDBNull(4) ? 0 : Convert.ToInt64(columns.GetValue(4), System.Globalization.CultureInfo.InvariantCulture)));
            }

            var keyColumns = new HashSet<DbColumnReference>();
            if (primaryKeys != null)
            {
                int schema = Ordinal(primaryKeys, "schema_name"), table = Ordinal(primaryKeys, "table_name"), column = Ordinal(primaryKeys, "column_name");
                while (primaryKeys.Read())
                {
                    keyColumns.Add(new DbColumnReference(Text(primaryKeys, schema), Text(primaryKeys, table), Text(primaryKeys, column)));
                }
            }

            var result = new DbModel { Name = databaseName };
            foreach (var table in rows.GroupBy(r => (r.Schema, r.Table))
                                      .OrderBy(g => g.Key.Schema, StringComparer.Ordinal)
                                      .ThenBy(g => g.Key.Table, StringComparer.Ordinal))
            {
                var dbTable = new DbTable
                {
                    Schema = table.Key.Schema,
                    Name = table.Key.Table,
                    DisplayName = table.Key.Schema == null || table.Key.Schema == currentSchema
                        ? table.Key.Table
                        : table.Key.Schema + "." + table.Key.Table,
                };
                foreach (var row in table.OrderBy(r => r.Ordinal).ThenBy(r => r.Column, StringComparer.Ordinal))
                {
                    dbTable.Columns.Add(new QueryTree.Models.DbColumn
                    {
                        Table = dbTable,
                        Name = row.Column,
                        DataType = row.DataType,
                        IsPrimaryKey = keyColumns.Contains(new DbColumnReference(row.Schema, row.Table, row.Column)),
                    });
                }
                result.Tables.Add(dbTable);
            }

            var fkData = new List<Tuple<DbColumnReference, DbColumnReference>>();
            if (importedKeys != null)
            {
                int fkSchema = Ordinal(importedKeys, "fk_schema_name"), fkTable = Ordinal(importedKeys, "fk_table_name"), fkColumn = Ordinal(importedKeys, "fk_column_name");
                int pkSchema = Ordinal(importedKeys, "pk_schema_name"), pkTable = Ordinal(importedKeys, "pk_table_name"), pkColumn = Ordinal(importedKeys, "pk_column_name");
                int fkDatabase = Ordinal(importedKeys, "fk_database_name"), pkDatabase = Ordinal(importedKeys, "pk_database_name");
                while (importedKeys.Read())
                {
                    // Only keys between tables of this database (the model has no others).
                    if (databaseName != null && (!SameDatabase(Text(importedKeys, fkDatabase), databaseName) || !SameDatabase(Text(importedKeys, pkDatabase), databaseName)))
                        continue;
                    fkData.Add(Tuple.Create(
                        new DbColumnReference(Text(importedKeys, fkSchema), Text(importedKeys, fkTable), Text(importedKeys, fkColumn)),
                        new DbColumnReference(Text(importedKeys, pkSchema), Text(importedKeys, pkTable), Text(importedKeys, pkColumn))));
                }
            }

            ApplyForeignKeys(result, fkData);
            return result;

            // SHOW output names its columns in lower case; look them up in any case. -1: missing.
            static int Ordinal(DbDataReader reader, string name)
            {
                for (int i = 0; i < reader.FieldCount; i++)
                    if (string.Equals(reader.GetName(i), name, StringComparison.OrdinalIgnoreCase)) return i;
                return -1;
            }

            static string Text(DbDataReader reader, int ordinal) =>
                ordinal < 0 || reader.IsDBNull(ordinal) ? null : Convert.ToString(reader.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture);

            // The configured name may be unquoted (folded to upper case by Snowflake); a missing
            // database column (null) doesn't exclude the key.
            static bool SameDatabase(string reported, string configured) =>
                reported == null || string.Equals(reported, configured, StringComparison.Ordinal)
                || string.Equals(reported, configured.ToUpperInvariant(), StringComparison.Ordinal);
        }

        public bool CheckConnection(DatabaseConnection connection)
        {
            bool result = false;

            string error;
            bool success = TryUseDbConnection(connection, (conn) =>
            {
                DbCommand cmd = null;

                switch (connection.Type)
                {
                    case DatabaseType.MySQL:
                        cmd = CreateCommand(connection.Type, conn, "SHOW VARIABLES LIKE 'version'");
                        break;
                    case DatabaseType.SQLServer:
                        cmd = CreateCommand(connection.Type, conn, "SELECT @@VERSION");
                        break;
                    case DatabaseType.PostgreSQL:
                        // Previously missing: cmd stayed null, the NullReferenceException was
                        // swallowed by TryUseDbConnection and every PostgreSQL connection
                        // reported as unreachable.
                        cmd = CreateCommand(connection.Type, conn, "SELECT version()");
                        break;
                    case DatabaseType.Snowflake:
                        cmd = CreateCommand(connection.Type, conn, "SELECT CURRENT_VERSION()");
                        break;
                    default:
                        throw new NotSupportedException($"No status check for database type {connection.Type}.");
                }

                using (var reader = cmd.ExecuteReader())
                {
                    result = reader.HasRows;
                }
            }, out error);

            return success && result;
        }

        /// <summary>Opens the connection's database (over SSH if configured) and runs <paramref name="action"/>. Virtual for tests.</summary>
        public virtual bool TryUseDbConnection(DatabaseConnection connection, Action<DbConnection> action, out string error)
        {
            // A Snowflake key pair connection signs in with its stored private key, not a password.
            var snowflake = SnowflakeSettings.From(connection);
            bool keyPair = snowflake != null && connection.AuthMethod == DatabaseAuthMethod.KeyPair;
            if (keyPair)
                snowflake = snowflake with { KeyPair = SnowflakeKeyPair.Load(_passwordManager, connection.DatabaseConnectionID) };
            string password = keyPair ? null : _passwordManager.GetSecret(SecretKeys.DatabasePassword(connection.DatabaseConnectionID));
            SshProxyCredentials credentials = null;
            if (connection.UseSsh)
                credentials = new SshProxyCredentials(_passwordManager, connection);
            bool ok = TryUseDbConnection(connection.Type, connection.Server, connection.Port, connection.UseSsh, connection.SshServer, connection.SshPort, credentials,
                connection.SshHostKeyFingerprint, connection.Username, password, connection.DatabaseName, action, out error, out string hostKeyFingerprint,
                snowflake);

            // Trust on first use: the tunnel accepted the key its server presented, so the
            // connection trusts that key from now on (even if the database step then failed).
            if (connection.UseSsh && string.IsNullOrWhiteSpace(connection.SshHostKeyFingerprint) && hostKeyFingerprint != null)
                RecordSshHostKey(connection, hostKeyFingerprint);

            return ok;
        }

        /// <summary>
        /// Stores <paramref name="fingerprint"/> as the connection's trusted SSH host key, unless
        /// one was stored meanwhile or the connection's SSH server changed since it was loaded.
        /// </summary>
        internal void RecordSshHostKey(DatabaseConnection connection, string fingerprint)
        {
            connection.SshHostKeyFingerprint = fingerprint;
            if (_scopeFactory == null) return;
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                int id = connection.DatabaseConnectionID;
                string sshServer = connection.SshServer;
                int? sshPort = connection.SshPort;
                int updated = db.DatabaseConnections
                    .Where(c => c.DatabaseConnectionID == id && c.UseSsh && c.SshHostKeyFingerprint == null
                                && c.SshServer == sshServer && c.SshPort == sshPort)
                    .ExecuteUpdate(u => u.SetProperty(c => c.SshHostKeyFingerprint, fingerprint));
                if (updated > 0)
                    _logger.LogInformation("Trusted SSH host key {Fingerprint} for connection {ConnectionId} on first use.", fingerprint, id);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Could not record the SSH host key for connection {ConnectionId}", connection.DatabaseConnectionID);
            }
        }

        /// <summary>
        /// Opens a database (through an SSH tunnel when <paramref name="useSsh"/>) and runs
        /// <paramref name="action"/>. The SSH server must present the host key
        /// <paramref name="trustedHostKeyFingerprint"/> names (null: any key, trust on first use);
        /// <paramref name="hostKeyFingerprint"/> is the key the tunnel accepted (null without SSH
        /// or when the tunnel failed). <paramref name="snowflake"/>: the account, warehouse, schema
        /// and role of a Snowflake connection (which has no server/port and no SSH tunnel).
        /// </summary>
        public bool TryUseDbConnection(DatabaseType type, string server, int port, bool useSsh, string sshServer, int? sshPort, SshProxyCredentials credentials, string trustedHostKeyFingerprint, string username, string password, string databaseName, Action<DbConnection> action, out string error, out string hostKeyFingerprint, SnowflakeSettings snowflake = null)
        {
            return TryUseDbConnection(type, server, port, useSsh, sshServer, sshPort, credentials, trustedHostKeyFingerprint, username, password, databaseName,
                action, out error, out hostKeyFingerprint, out _, snowflake);
        }

        /// <summary>
        /// "Test connection": opens the database as <see cref="TryUseDbConnection(DatabaseType, string, int, bool, string, int?, SshProxyCredentials, string, string, string, string, Action{DbConnection}, out string, out string, SnowflakeSettings)"/>
        /// does and records nothing, reporting the host key the SSH server presented (accepted or
        /// not) so the user can confirm it. Virtual for tests (no SSH server needed).
        /// </summary>
        public virtual ConnectionTestOutcome TestDbConnection(DatabaseType type, string server, int port, bool useSsh, string sshServer, int? sshPort, SshProxyCredentials credentials, string trustedHostKeyFingerprint, string username, string password, string databaseName, SnowflakeSettings snowflake = null)
        {
            bool ok = TryUseDbConnection(type, server, port, useSsh, sshServer, sshPort, credentials, trustedHostKeyFingerprint, username, password, databaseName,
                conn => { return; }, out string error, out _, out string presented, snowflake);
            return new ConnectionTestOutcome(ok, ok ? null : error, useSsh ? presented : null);
        }

        private bool TryUseDbConnection(DatabaseType type, string server, int port, bool useSsh, string sshServer, int? sshPort, SshProxyCredentials credentials, string trustedHostKeyFingerprint, string username, string password, string databaseName, Action<DbConnection> action, out string error, out string hostKeyFingerprint, out string presentedHostKeyFingerprint, SnowflakeSettings snowflake)
        {
            error = null;
            hostKeyFingerprint = null;
            presentedHostKeyFingerprint = null;
            if (type == DatabaseType.Snowflake && useSsh)
            {
                // The API refuses this; a stored row that says otherwise isn't tunnelled either.
                error = "SSH tunnels aren't supported for Snowflake connections.";
                return false;
            }
            string accepted = null, presented = null;
            bool databaseAccessDenied = false;
            try
            {
                if (useSsh)
                {
                    try
                    {
                        return SSHProxyManager.TryUseProxy(server, port, sshServer, sshPort.GetValueOrDefault(22), credentials, trustedHostKeyFingerprint,
                            proxy =>
                            {
                                accepted = proxy.HostKeyFingerprint;
                                using (var conn = GetDbConnection(type, proxy.ProxyServer, proxy.ProxyPort, username, password, databaseName, null))
                                {
                                    action(conn);
                                }
                            }, out error, out presented);
                    }
                    finally
                    {
                        hostKeyFingerprint = accepted;
                        presentedHostKeyFingerprint = presented;
                    }
                }
                else
                {
                    using (var conn = GetDbConnection(type, server, port, username, password, databaseName, snowflake))
                    {
                        action(conn);
                        return true;
                    }
                }
            }
            catch (MySqlException e)
            {
                if (e.InnerException != null && e.InnerException.Message != null && e.InnerException.Message.StartsWith("Access denied"))
                {
                    databaseAccessDenied = true;
                }
                else
                {
                    // Any other MySQL failure (host unreachable, query rejected) is reported like
                    // the other providers' errors, not thrown: callers turn it into ok=false / 502.
                    _logger.LogError(e, "Unable to query db");
                    error = e.Message;
                }
            }
            catch (SqlException e)
            {
                _logger.LogError(e, "Unable to query db");
                error = e.Message;
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Unable to query db");
                error = e.Message;
            }

            if (databaseAccessDenied)
            {
                error = string.Format("Access denied for user='{0}'. Please check username and password are correct.", username);
            }
            return error == null;
        }

        public bool TryUseDbConnection(DatabaseType type, string server, int port, bool useSsh, string sshServer, int? sshPort,  SshProxyCredentials credentials, string trustedHostKeyFingerprint, string username, string password, string databaseName, out string error, SnowflakeSettings snowflake = null)
        {
            return TryUseDbConnection(type, server, port, useSsh, sshServer, sshPort, credentials, trustedHostKeyFingerprint, username, password, databaseName, conn => { return; }, out error, out _, snowflake);
        }

        private static DbConnection GetDbConnection(DatabaseType type, string server, int port, string username, string password, string databaseName, SnowflakeSettings snowflake)
        {
            var conn = new DbConnectionFactory().Create(type, server, port, username, password, databaseName, snowflake);
            conn?.Open();
            return conn;
        }

        public static DbCommand CreateCommand(DatabaseType type, DbConnection conn, string commandText)
        {
            // The provider's own command type (SqlCommand / NpgsqlCommand / MySqlCommand).
            var cmd = conn.CreateCommand();
            cmd.CommandText = commandText;
            return cmd;
        }

        /// <summary>
        /// A command for SQL the Engine generated: its text plus the user-typed values bound as
        /// string parameters. PostgreSQL parameters are sent untyped so the server infers the
        /// type from the comparison, as it would for a quoted literal. Snowflake placeholders are
        /// <c>:1</c>, <c>:2</c>, …: Snowflake.Data binds a parameter by its name exactly as given
        /// and the server matches <c>:1</c> to the binding named <c>1</c>, so the colon is dropped.
        /// </summary>
        public static DbCommand CreateCommand(DatabaseType type, DbConnection conn, Engine.EngineCommand engineCommand)
        {
            var cmd = CreateCommand(type, conn, engineCommand.Sql);
            foreach (var parameter in engineCommand.Parameters)
            {
                var p = cmd.CreateParameter();
                p.ParameterName = ParameterName(type, parameter.Key);
                p.DbType = System.Data.DbType.String;
                p.Value = parameter.Value;
                if (p is NpgsqlParameter npgsqlParameter)
                {
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Unknown;
                }
                cmd.Parameters.Add(p);
            }
            return cmd;
        }

        /// <summary>The driver's name for the Engine's bind parameter <paramref name="placeholder"/>.</summary>
        internal static string ParameterName(DatabaseType type, string placeholder)
        {
            if (type == DatabaseType.Snowflake && placeholder != null
                && placeholder.StartsWith(Engine.SqlValues.SnowflakeParameterPrefix, StringComparison.Ordinal))
            {
                return placeholder.Substring(Engine.SqlValues.SnowflakeParameterPrefix.Length);
            }
            return placeholder;
        }

        // Sometimes DbDataReader.GetDataTypeName returns a length specifier, which isn't useful
        // to QueryTree, is different to the GetDbModel data and breaks things. This removes it
        private string RemoveLengthSpecifier(string databaseType)
        {
            var re = new Regex("\\([0-9]*\\)$");
            return re.Replace(databaseType, "");
        }

        /// <summary>
        /// Runs <paramref name="definition"/> (a saved definition wrapper or a bare version 1 node
        /// list; older versions are upgraded by the Engine) for <paramref name="nodeId"/>.
        /// </summary>
        public QueryResponse GetData(DatabaseConnection connection, string definition, string nodeId, int? startRow, int? rowCount)
        {
            var data = new QueryResponse() { Status = "ok" };

            string error;
            string definitionError = null;
            bool success = TryUseDbConnection(connection, (dbCon) =>
            {
                var dbModel = GetDbModel(connection);

                bool logQueries = _config.GetValue<bool>("LogQueries", false);

                Engine.EngineCommand fetchCommand, countCommand;
                try
                {
                    // Build both commands before running either: a definition the engine
                    // refuses is the report's fault, not the database's.
                    var engine = new Engine.Query((Engine.DatabaseType)connection.Type, definition, TablesFor(dbModel, definition));
                    fetchCommand = engine.GetCommand(nodeId, startRow, rowCount);
                    countCommand = engine.GetRowCountCommand(nodeId);
                }
                catch (Engine.QueryDefinitionException e)
                {
                    // Refused before any SQL ran: unsafe node ids, a table not in the schema,
                    // a selected node that isn't in the graph, ...
                    definitionError = e.Message;
                    return;
                }

                // User-typed values are bind parameters (GetCommand), never part of the SQL text.
                using (var cmd = DbManager.CreateCommand(connection.Type, dbCon, fetchCommand))
                {
                    using (var reader = cmd.ExecuteReader())
                    {
                        for (int i = 0; i < reader.FieldCount; i++)
                        {
                            data.Columns.Add(reader.GetName(i));
                            data.ColumnTypes.Add(RemoveLengthSpecifier(reader.GetDataTypeName(i)));
                        }

                        while (reader.Read())
                        {
                            var row = new List<object>();
                            for (int i = 0; i < reader.VisibleFieldCount; i++)
                            {
                                object val = reader.GetValue(i);
                                if (val == DBNull.Value)
                                {
                                    row.Add(null);
                                }
                                else
                                {
                                    row.Add(val);
                                }
                            }
                            data.Rows.Add(row);
                        }

                        if (logQueries)
                        {
                            data.Query = cmd.CommandText;
                        }
                    }
                }

                using (var cmd = DbManager.CreateCommand(connection.Type, dbCon, countCommand))
                {
                    // we don't know if the scalar will be an int/long/other so we have to convert to avoid an unboxing error
                    data.RowCount = (long)Convert.ChangeType(cmd.ExecuteScalar(), typeof(long));
                }

            }, out error);

            if (definitionError != null)
            {
                data = new QueryResponse() { Status = "error", ErrorText = definitionError, DefinitionRejected = true };
            }
            else if (!success)
            {
                data = new QueryResponse() { Status = "error", ErrorText = error };
            }

            return data;
        }

        /// <summary>
        /// Runs a saved report (<see cref="Query.QueryDefinition"/>, upgraded to the current
        /// <c>SchemaVersion</c> first, exactly as the Engine will read it) on its connection.
        /// Shared by the results / export endpoints and the scheduled report emails, so they
        /// fail the same way: <c>Status != "ok"</c> on failure, with
        /// <see cref="QueryResponse.DefinitionRejected"/> set when the saved definition can't be
        /// run at all (a stored-data problem) rather than the database rejecting the query.
        /// </summary>
        public QueryResponse GetSavedQueryData(Query query, int? startRow, int? rowCount)
        {
            static QueryResponse Rejected(string message) =>
                new QueryResponse { Status = "error", ErrorText = message, DefinitionRejected = true };

            System.Text.Json.Nodes.JsonObject definition = null;
            string nodes = null, selectedNodeId = null;
            if (!string.IsNullOrWhiteSpace(query.QueryDefinition))
            {
                System.Text.Json.Nodes.JsonNode parsed = null;
                try
                {
                    parsed = System.Text.Json.Nodes.JsonNode.Parse(query.QueryDefinition);
                }
                catch (System.Text.Json.JsonException)
                {
                    // Not JSON: reported below like any other unusable definition.
                }

                if (parsed != null)
                {
                    try
                    {
                        definition = Engine.QuerySchema.Upgrade(parsed);
                    }
                    catch (Engine.QueryDefinitionException ex)
                    {
                        // e.g. saved by a newer QueryTree than this one
                        return Rejected("This report's saved definition can't be run: " + ex.Message);
                    }

                    try
                    {
                        nodes = definition["Nodes"]?.ToJsonString();
                        selectedNodeId = definition["SelectedNodeId"]?.ToString();
                    }
                    catch (InvalidOperationException)
                    {
                        // Keys present, but not of the expected kinds.
                    }
                }
            }

            if (nodes == null || string.IsNullOrEmpty(selectedNodeId))
            {
                return Rejected("This report's saved definition is missing or unreadable. Open it in the builder and save it again.");
            }

            // Definitions saved before node ids were checked (or written straight to the
            // database) are refused here too; the Engine would refuse them anyway.
            if (Engine.QueryDefinitionValidator.ValidateNodes(nodes) is string nodesError)
            {
                return Rejected("This report's saved definition can't be run: " + nodesError);
            }

            var data = GetData(query.DatabaseConnection, definition.ToJsonString(), selectedNodeId, startRow, rowCount);
            if (data.DefinitionRejected)
            {
                return Rejected("This report's saved definition can't be run: " + data.ErrorText);
            }
            return data;
        }

        /// <summary>
        /// Generates (without executing) the SQL the engine would run for <paramref name="nodeId"/>,
        /// with user-typed values shown as escaped literals where the executed query binds parameters.
        /// Used by the SPA builder to show the generated query. Throws if the graph can't be built.
        /// </summary>
        public string GetSql(DatabaseConnection connection, string definition, string nodeId, int? startRow, int? rowCount)
        {
            var dbModel = GetDbModel(connection);
            if (dbModel == null)
            {
                throw new InvalidOperationException("The database model could not be loaded.");
            }

            var engine = new Engine.Query((Engine.DatabaseType)connection.Type, definition, TablesFor(dbModel, definition));
            return engine.GetSql(nodeId, startRow, rowCount);
        }

        /// <summary>The tables of <paramref name="dbModel"/> that the definition's Data Table nodes name.</summary>
        private static List<Engine.ITableInfo> TablesFor(DbModel dbModel, string definition)
        {
            var tableNames = ExtractTableNamesFromNodes(definition);
            return dbModel.Tables.Where(t => tableNames.Contains(t.DisplayName)).Select(t => t as Engine.ITableInfo).ToList();
        }

        private static List<string> ExtractTableNamesFromNodes(string definition)
        {
            List<string> results = new List<string>();
            // Read the nodes as the Engine will: upgraded to the current definition version.
            if (Engine.QuerySchema.Upgrade(definition)[Engine.QuerySchema.NodesKey] is System.Text.Json.Nodes.JsonArray nodes)
            {
                foreach (var node in nodes.OfType<System.Text.Json.Nodes.JsonObject>())
                {
                    if (node["Type"]?.GetValue<string>() == "Data Table")
                    {
                        string tableNameStr = node["Table"]?.GetValue<string>();
                        if (tableNameStr != null && !results.Contains(tableNameStr))
                        {
                            results.Add(tableNameStr);
                        }
                    }
                }
            }

            return results;
        }
    }

    /// <summary>
    /// Builds provider connection strings with the providers' builders, which quote each
    /// value. (Formatting them by hand let a ';' in a password, user or database name add
    /// keywords, e.g. "AllowLoadLocalInfile=true" for MySQL or "Integrated Security=true"
    /// for SQL Server.)
    /// </summary>
    public sealed class DbConnectionFactory
    {
        /// <summary>
        /// Seconds Snowflake.Data may spend opening a connection. Its own default makes an
        /// unreachable account hold a request thread for about 90 seconds.
        /// </summary>
        internal const int SnowflakeConnectionTimeoutSeconds = 20;

        /// <summary>
        /// The provider connection string. Snowflake's names its account, warehouse, schema and
        /// role (<paramref name="snowflake"/>; <paramref name="server"/> and <paramref name="port"/>
        /// are unused) and never the password: <see cref="Create"/> hands that to the driver as a
        /// <see cref="System.Security.SecureString"/>. With a key pair
        /// (<see cref="SnowflakeSettings.KeyPair"/>) it selects the driver's <c>snowflake_jwt</c>
        /// authenticator and carries the private key and passphrase, which the driver only takes
        /// from the connection string (it masks both in its own logs); QueryTree never logs it.
        /// </summary>
        public string ConnectionString(DatabaseType type, string server, int port, string username, string password, string databaseName, SnowflakeSettings snowflake = null)
        {
            switch (type)
            {
                case DatabaseType.Snowflake:
                    {
                        var builder = new SnowflakeDbConnectionStringBuilder();
                        builder["account"] = snowflake?.Account ?? "";
                        builder["connection_timeout"] = SnowflakeConnectionTimeoutSeconds;
                        builder["user"] = username ?? "";
                        if (!string.IsNullOrWhiteSpace(databaseName)) builder["db"] = databaseName;
                        if (!string.IsNullOrWhiteSpace(snowflake?.Schema)) builder["schema"] = snowflake.Schema;
                        if (!string.IsNullOrWhiteSpace(snowflake?.Warehouse)) builder["warehouse"] = snowflake.Warehouse;
                        if (!string.IsNullOrWhiteSpace(snowflake?.Role)) builder["role"] = snowflake.Role;
                        if (snowflake?.KeyPair is { } keyPair)
                        {
                            // The builder quotes the values; the driver's parser reads them back
                            // whole ('=' and newlines included: SnowflakeConnectionApiTests).
                            builder["authenticator"] = "snowflake_jwt";
                            builder["private_key"] = keyPair.PrivateKey ?? "";
                            if (keyPair.Passphrase != null) builder["private_key_pwd"] = keyPair.Passphrase;
                        }
                        return builder.ConnectionString;
                    }
                case DatabaseType.MySQL:
                    return new MySqlConnectionStringBuilder
                    {
                        Server = server ?? "",
                        Port = (uint)Math.Max(0, port),
                        UserID = username ?? "",
                        Password = password ?? "",
                        Database = databaseName ?? "",
                        ConvertZeroDateTime = true,
                        SslMode = MySqlSslMode.Preferred
                    }.ConnectionString;
                case DatabaseType.PostgreSQL:
                    return new NpgsqlConnectionStringBuilder
                    {
                        Host = server ?? "",
                        Port = port,
                        Username = username ?? "",
                        Password = password ?? "",
                        Database = databaseName ?? ""
                    }.ConnectionString;
                case DatabaseType.SQLServer:
                    return new SqlConnectionStringBuilder
                    {
                        DataSource = string.Format(System.Globalization.CultureInfo.InvariantCulture, "tcp:{0},{1}", server, port),
                        InitialCatalog = databaseName ?? "",
                        UserID = username ?? "",
                        Password = password ?? "",
                        Encrypt = SqlConnectionEncryptOption.Mandatory,
                        TrustServerCertificate = true
                    }.ConnectionString;
                default:
                    return null;
            }
        }

        public DbConnection Create(DatabaseType type, string server, int port, string username, string password, string databaseName, SnowflakeSettings snowflake = null)
        {
            var connectionString = ConnectionString(type, server, port, username, password, databaseName, snowflake);
            switch (type)
            {
                case DatabaseType.Snowflake:
                    var snowflakeConnection = new SnowflakeDbConnection(connectionString);
                    if (snowflake?.KeyPair == null)
                        snowflakeConnection.Password = new System.Net.NetworkCredential("", password ?? "").SecurePassword;
                    return snowflakeConnection;
                case DatabaseType.MySQL: return new MySqlConnection(connectionString);
                case DatabaseType.PostgreSQL: return new NpgsqlConnection(connectionString);
                case DatabaseType.SQLServer: return new SqlConnection(connectionString);
                default: return null;
            }
        }
    }

    /// <summary>
    /// What a Snowflake connection needs besides user, password and database (Snowflake has no
    /// host/port: the account identifier names the endpoint). Role is optional.
    /// <see cref="KeyPair"/>: key pair authentication (null: the password).
    /// </summary>
    public sealed record SnowflakeSettings(string Account, string Warehouse, string Schema, string Role)
    {
        /// <summary>The private key (and passphrase) to sign in with instead of a password; null for password sign-in.</summary>
        public SnowflakeKeyPair KeyPair { get; init; }

        /// <summary>The settings stored on <paramref name="connection"/>; null unless it is a Snowflake one.</summary>
        public static SnowflakeSettings From(DatabaseConnection connection) =>
            connection?.Type == DatabaseType.Snowflake
                ? new SnowflakeSettings(connection.Account, connection.Warehouse, connection.SchemaName, connection.Role)
                : null;
    }
}
