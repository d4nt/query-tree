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
using QueryTree.ViewModels;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;


namespace QueryTree.Managers
{
    public class DbManager
    {
        private IPasswordManager _passwordManager;
        private IMemoryCache _cache;
        private IConfiguration _config;
        private readonly ILogger _logger;

        public DbManager(IPasswordManager passwordManager, IMemoryCache cache, IConfiguration config, ILoggerFactory loggerFactory)
        {
            _passwordManager = passwordManager;
            _cache = cache;
            _config = config;
            _logger = loggerFactory.CreateLogger<DbManager>();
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
                            + "                    AND TC.CONSTRAINT_NAME = KU.CONSTRAINT_NAME "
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
                            + "                    AND TC.CONSTRAINT_NAME = KU.CONSTRAINT_NAME "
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
            var columnLookup = dbModel.Tables.SelectMany(t => t.Columns)
                                      .Select(c => c as Models.DbColumn)
                                      .ToDictionary(c => new DbColumnReference(c.Table.Schema, c.Table.Name, c.Name));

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

        /// <summary>Only the legacy jQuery UI uses this (ApiController); remove it with the legacy UI.</summary>
        public DbJoinStructure GetJoinStructure(DbTable table)
        {
            var result = new DbJoinStructure
            {
                DisplayName = table.DisplayName
            };

            foreach(var column in table.Columns.Select(c => c as Models.DbColumn))
            {
                result.Columns.Add(column.Name);
                result.ColumnTypes.Add(column.DataType);
                result.ShowColumns.Add(column.IsPrimaryKey == false && column.Parent == null && column.Name.EndsWith("id", StringComparison.OrdinalIgnoreCase) == false);
            }

            Stack<DbTable> tableQueue = new Stack<DbTable>();
            tableQueue.Push(table);

            Stack<DbJoinStructure> joinQueue = new Stack<DbJoinStructure>();
            joinQueue.Push(result);

            HashSet<DbTable> visited = new HashSet<DbTable>();

            while (tableQueue.Any())
            {
                var currTable = tableQueue.Pop();
                var currJoin = joinQueue.Pop();

                if (visited.Contains(currTable) == false)
                {
                    visited.Add(currTable);

                    foreach (var col in currTable.Columns)
                    {
                        if (col.Parent != null)
                        {
                            tableQueue.Push(col.Parent.Table);

                            // add parent child relation columns to this
                            var parent = new DbJoinStructure
                            {
                                ChildJoinColumn = col.Name,
                                ParentJoinColumn = col.Parent.Name,
                                DisplayName = col.Parent.Table.DisplayName,
                            };

                            foreach (var column in col.Parent.Table.Columns)
                            {
                                parent.Columns.Add(column.Name);
                                parent.ColumnTypes.Add(column.DataType);
                                parent.ShowColumns.Add(column.IsPrimaryKey == false && column.Parent == null);
                            }

                            currJoin.Parents.Add(parent);
                            joinQueue.Push(parent);
                        }
                    }
                }
            }

            return result;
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
            string password = _passwordManager.GetSecret(SecretKeys.DatabasePassword(connection.DatabaseConnectionID));
            SshProxyCredentials credentials = null;
            if (connection.UseSsh)
                credentials = new SshProxyCredentials(_passwordManager, connection);
            return TryUseDbConnection(connection.Type, connection.Server, connection.Port, connection.UseSsh, connection.SshServer, connection.SshPort, credentials, connection.Username, password, connection.DatabaseName, action, out error);
        }

        public bool TryUseDbConnection(DatabaseType type, string server, int port, bool useSsh, string sshServer, int? sshPort, SshProxyCredentials credentials, string username, string password, string databaseName, Action<DbConnection> action, out string error)
        {
            error = null;
            bool databaseAccessDenied = false;
            try
            {
                if (useSsh)
                {
                    return SSHProxyManager.TryUseProxy(server, port, sshServer, sshPort.GetValueOrDefault(22), credentials,
                        proxy =>
                        {
                            using (var conn = GetDbConnection(type, proxy.ProxyServer, proxy.ProxyPort, username, password, databaseName))
                            {
                                action(conn);
                            }
                        }, out error);
                }
                else
                {
                    using (var conn = GetDbConnection(type, server, port, username, password, databaseName))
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

        public bool TryUseDbConnection(DatabaseType type, string server, int port, bool useSsh, string sshServer, int? sshPort,  SshProxyCredentials credentials, string username, string password, string databaseName, out string error)
        {
            return TryUseDbConnection(type, server, port, useSsh, sshServer, sshPort, credentials, username, password, databaseName, conn => { return; }, out error);
        }

        private static DbConnection GetDbConnection(DatabaseType type, string server, int port, string username, string password, string databaseName)
        {
            var conn = new DbConnectionFactory().Create(type, server, port, username, password, databaseName);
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
        /// type from the comparison, as it would for a quoted literal.
        /// </summary>
        public static DbCommand CreateCommand(DatabaseType type, DbConnection conn, Engine.EngineCommand engineCommand)
        {
            var cmd = CreateCommand(type, conn, engineCommand.Sql);
            foreach (var parameter in engineCommand.Parameters)
            {
                var p = cmd.CreateParameter();
                p.ParameterName = parameter.Key;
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

        // Sometimes DbDataReader.GetDataTypeName returns a length specifier, which isn't useful
        // to QueryTree, is different to the GetDbModel data and breaks things. This removes it
        private string RemoveLengthSpecifier(string databaseType)
        {
            var re = new Regex("\\([0-9]*\\)$");
            return re.Replace(databaseType, "");
        }

        public QueryResponse GetData(DatabaseConnection connection, string nodes, string nodeId, int? startRow, int? rowCount)
        {
            var data = new QueryResponse() { Status = "ok" };

            string error;
            string definitionError = null;
            bool success = TryUseDbConnection(connection, (dbCon) =>
            {
                var dbModel = GetDbModel(connection);

                var tableNames = ExtractTableNamesFromNodes(nodes).ToList();
                var dbTables = dbModel.Tables.Where(t => tableNames.Contains(t.DisplayName)).Select(t => t as Engine.ITableInfo).ToList();

                bool logQueries = _config.GetValue<bool>("LogQueries", false);

                Engine.EngineCommand fetchCommand, countCommand;
                try
                {
                    // Build both commands before running either: a definition the engine
                    // refuses is the report's fault, not the database's.
                    var engine = new Engine.Query((Engine.DatabaseType)connection.Type, nodes, dbTables);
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
        /// Generates (without executing) the SQL the engine would run for <paramref name="nodeId"/>,
        /// with user-typed values shown as escaped literals where the executed query binds parameters.
        /// Used by the SPA builder to show the generated query. Throws if the graph can't be built.
        /// </summary>
        public string GetSql(DatabaseConnection connection, string nodes, string nodeId, int? startRow, int? rowCount)
        {
            var dbModel = GetDbModel(connection);
            if (dbModel == null)
            {
                throw new InvalidOperationException("The database model could not be loaded.");
            }

            var tableNames = ExtractTableNamesFromNodes(nodes).ToList();
            var dbTables = dbModel.Tables.Where(t => tableNames.Contains(t.DisplayName)).Select(t => t as Engine.ITableInfo).ToList();
            var engine = new Engine.Query((Engine.DatabaseType)connection.Type, nodes, dbTables);
            return engine.GetSql(nodeId, startRow, rowCount);
        }

        private static List<string> ExtractTableNamesFromNodes(string nodeJson)
        {
            List<string> results = new List<string>();
            if (System.Text.Json.Nodes.JsonNode.Parse(nodeJson) is System.Text.Json.Nodes.JsonArray nodes)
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
        public string ConnectionString(DatabaseType type, string server, int port, string username, string password, string databaseName)
        {
            switch (type)
            {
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

        public DbConnection Create(DatabaseType type, string server, int port, string username, string password, string databaseName)
        {
            var connectionString = ConnectionString(type, server, port, username, password, databaseName);
            switch (type)
            {
                case DatabaseType.MySQL: return new MySqlConnection(connectionString);
                case DatabaseType.PostgreSQL: return new NpgsqlConnection(connectionString);
                case DatabaseType.SQLServer: return new SqlConnection(connectionString);
                default: return null;
            }
        }
    }
}
