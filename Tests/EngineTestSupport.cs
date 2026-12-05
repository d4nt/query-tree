using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace QueryTree.Engine.Tests
{
    /// <summary>
    /// Shared schema and node builders for the per-dialect SQL generation tests.
    /// </summary>
    public static class EngineTestSupport
    {
        public static readonly DatabaseType[] Dialects = { DatabaseType.SQLServer, DatabaseType.PostgreSQL, DatabaseType.MySQL };

        public static IEnumerable<object[]> AllDialects() => Dialects.Select(d => new object[] { d });

        /// <summary>
        /// employees: ID int (0), Name varchar (1), DeptID int (2), Hired datetime (3), Active bit (4), Notes xml (5).
        /// departments: ID int (0), Name varchar (1).
        /// </summary>
        public static List<ITableInfo> Tables => new List<ITableInfo>
        {
            new MockTableInfo
            {
                DisplayName = "employees",
                Columns = new List<IColumnInfo>
                {
                    new MockColumnInfo { Name = "ID", DataType = "int" },
                    new MockColumnInfo { Name = "Name", DataType = "varchar" },
                    new MockColumnInfo { Name = "DeptID", DataType = "int" },
                    new MockColumnInfo { Name = "Hired", DataType = "datetime" },
                    new MockColumnInfo { Name = "Active", DataType = "bit" },
                    new MockColumnInfo { Name = "Notes", DataType = "xml" },
                }
            },
            new MockTableInfo
            {
                DisplayName = "departments",
                Columns = new List<IColumnInfo>
                {
                    new MockColumnInfo { Name = "ID", DataType = "int" },
                    new MockColumnInfo { Name = "Name", DataType = "varchar" },
                }
            },
            new MockTableInfo
            {
                DisplayName = "sales.orders",
                Columns = new List<IColumnInfo>
                {
                    new MockColumnInfo { Name = "ID", DataType = "int" },
                    new MockColumnInfo { Name = "Total", DataType = "decimal" },
                }
            },
        };

        public static string Json(params object[] nodes) => JsonSerializer.Serialize(nodes);

        public static Query BuildQuery(DatabaseType type, params object[] nodes) => new Query(type, Json(nodes), Tables);

        /// <summary>Displayed SQL (values as literals) for <paramref name="target"/>.</summary>
        public static string Sql(DatabaseType type, string target, params object[] nodes) => BuildQuery(type, nodes).GetSql(target);

        /// <summary>A node as Query builds it (for IsConfigured / column metadata checks).</summary>
        public static NodeBase Node(Query query, string id)
        {
            var nodes = (List<NodeBase>)typeof(Query).GetField("Nodes", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(query);
            return nodes.Single(n => n != null && n.ClientId == id);
        }

        public static Dictionary<string, object> Node(string id, string type, params object[] settings)
        {
            var node = new Dictionary<string, object> { ["Id"] = id, ["Type"] = type };
            for (var i = 0; i < settings.Length; i += 2)
            {
                node[(string)settings[i]] = settings[i + 1];
            }
            return node;
        }

        public static Dictionary<string, object> Table(string id = "e", string table = "employees") =>
            Node(id, "Data Table", "Table", table);

        public static Dictionary<string, object> Employees => Table("e", "employees");

        public static Dictionary<string, object> Departments => Table("d", "departments");

        public static Dictionary<string, object> Filter(string id, string input, int column, string op, string value, bool caseSensitive = false) =>
            Node(id, "Filter", "Inputs", new[] { input }, "FilterColumnIndex", column, "Operator", op, "FilterValue1", value, "CaseSensitive", caseSensitive);

        public static Dictionary<string, object> Join(string id, string left, string right, string joinType, string leftColumn = "DeptID", string rightColumn = "ID") =>
            Node(id, "Join", "Inputs", new[] { left, right }, "JoinType", joinType, "Table1Column", leftColumn, "Table2Column", rightColumn);

        /// <summary>The definition of one node: its CTE body (SQL Server / PostgreSQL) as written in the WITH clause.</summary>
        public static string Cte(string nodeId, string body) => "node_" + nodeId + " AS (" + body + ")";
    }
}
