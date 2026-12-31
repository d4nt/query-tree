using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Linq;

namespace QueryTree.Engine
{
    public class Query
    {
        private List<NodeBase> Nodes;
        
        /// <param name="queryJson">
        /// A saved definition (<c>{ "SchemaVersion": n, "Nodes": [...], … }</c>; no version = 1) or a
        /// bare version 1 node list. Older versions are upgraded first (<see cref="QuerySchema"/>).
        /// </param>
        public Query(DatabaseType type, string queryJson, IList<ITableInfo> tables)
        {
            var definition = QuerySchema.Upgrade(queryJson);
            if (!(definition[QuerySchema.NodesKey] is JsonArray nodes))
                throw new QueryDefinitionException("The report definition has no list of nodes.");

            var nodeSettings = nodes.Deserialize<List<Dictionary<string, object>>>()
                .Select(ns => ns.ToDictionary(kv => kv.Key, kv => NormalizeValue(kv.Value)))
                .ToList();

            // Node ids go into unquoted SQL aliases: refuse unsafe or clashing ids before
            // any SQL is built, whoever supplied the definition.
            QueryDefinitionValidator.EnsureValid(nodeSettings);

            Nodes = new List<NodeBase>();
            Nodes.AddRange(nodeSettings.Select(ns => CreateNode(ns, tables, type)));

            foreach (var node in Nodes.Where(n => (n is DataProcessorNode)))
            {
                var inputDict = Nodes.Where(n => (node as DataProcessorNode).Inputs.Contains(n.ClientId)).ToDictionary(n => n.ClientId);
                (node as DataProcessorNode).InputDict = inputDict;
            }

            foreach (var node in Nodes.Where(n => (n is IRequireConfiguration)))
            {
                (node as IRequireConfiguration).Configure(tables);
            }
        }

        private NodeBase CreateNode(Dictionary<string, object> nodeSettings, IList<ITableInfo> tables, DatabaseType type)
        {
            NodeBase n = null;

            // map the node_settings["Type"] to a node class
            if (nodeSettings["Type"].ToString() == "Data Table")
                n = new DatabaseTableNode();
            else if (nodeSettings["Type"].ToString() == "Sort")
                n = new SortNode();
            else if (nodeSettings["Type"].ToString() == "Select")
                n = new SelectNode();
            else if (nodeSettings["Type"].ToString() == "Filter")
                n = new FilterNode();
            else if (nodeSettings["Type"].ToString() == "Join")
                n = new JoinNode();
            else if (nodeSettings["Type"].ToString() == "Summarize")
                n = new SummarizeNode();
            else if (nodeSettings["Type"].ToString() == "Append")
                n = new AppendNode();
            else if (GraphNode.IsChartType(nodeSettings["Type"].ToString()))
                n = new GraphNode();
            else if (nodeSettings["Type"].ToString() == BoxPlotNode.TypeName)
                n = new BoxPlotNode();
            else if (nodeSettings["Type"].ToString() == "Extract")
                n = new ExtractNode();

            if (n != null)
            {
                n.ClientId = (string)nodeSettings["Id"];
                n.DatabaseType = type;

                // let this node setup update its settings
                n.UpdateSettings(nodeSettings);
            }

            return n;
        }

        /// <summary>
        /// SQL for displaying to a user: user-typed values are written as escaped string
        /// literals. Run <see cref="GetCommand"/> instead, which binds them as parameters.
        /// </summary>
        public string GetSql(string nodeId, int? offset = null, int? limit = null)
        {
            var node = FindNode(nodeId);
            UseValues(new SqlValues(node.DatabaseType, inline: true));
            return node.GetFetchDataQuery(offset, limit);
        }

        /// <summary>The fetch query for <paramref name="nodeId"/> with user values as bind parameters.</summary>
        public EngineCommand GetCommand(string nodeId, int? offset = null, int? limit = null)
        {
            var node = FindNode(nodeId);
            var values = new SqlValues(node.DatabaseType, inline: false);
            UseValues(values);
            return new EngineCommand(node.GetFetchDataQuery(offset, limit), values.Parameters);
        }

        /// <summary>Display form of the row-count query (see <see cref="GetSql"/>).</summary>
        public string GetRowCountSql(string nodeId)
        {
            var node = FindNode(nodeId);
            UseValues(new SqlValues(node.DatabaseType, inline: true));
            return node.GetCountQuerySql();
        }

        /// <summary>The row-count query for <paramref name="nodeId"/> with user values as bind parameters.</summary>
        public EngineCommand GetRowCountCommand(string nodeId)
        {
            var node = FindNode(nodeId);
            var values = new SqlValues(node.DatabaseType, inline: false);
            UseValues(values);
            return new EngineCommand(node.GetCountQuerySql(), values.Parameters);
        }

        private NodeBase FindNode(string nodeId)
        {
            var node = Nodes.FirstOrDefault(n => n != null && n.ClientId == nodeId);
            if (node == null)
                throw new QueryDefinitionException("The selected node does not exist in this report.");

            // Refuse a table missing from the schema before any SQL is built for this node
            // (downstream nodes would otherwise index into its empty column list).
            EnsureTablesExist(node, new HashSet<NodeBase>());
            return node;
        }

        private static void EnsureTablesExist(NodeBase node, HashSet<NodeBase> visited)
        {
            if (node == null || !visited.Add(node)) return;

            if (node is DatabaseTableNode table)
            {
                table.EnsureTableExists();
            }
            else if (node is DataProcessorNode processor && processor.Inputs != null && processor.InputDict != null)
            {
                foreach (var inputId in processor.Inputs)
                {
                    if (processor.InputDict.TryGetValue(inputId, out var input))
                    {
                        EnsureTablesExist(input, visited);
                    }
                }
            }
        }

        private void UseValues(SqlValues values)
        {
            foreach (var node in Nodes.Where(n => n != null))
            {
                node.Values = values;
            }
        }

        // System.Text.Json materializes `object` as JsonElement (unlike Newtonsoft's CLR
        // values). Normalize to the CLR types the node classes expect: scalars become
        // string/long/bool/null, arrays/objects become raw JSON text (nodes re-parse
        // arrays themselves via the serializer).
        internal static object NormalizeValue(object value)
        {
            if (value is JsonElement el)
            {
                switch (el.ValueKind)
                {
                    case JsonValueKind.String: return el.GetString();
                    case JsonValueKind.Number: return el.TryGetInt64(out long l) ? (object)l : el.GetDouble();
                    case JsonValueKind.True: return true;
                    case JsonValueKind.False: return false;
                    case JsonValueKind.Null:
                    case JsonValueKind.Undefined: return null;
                    default: return el.GetRawText();
                }
            }
            return value;
        }
    }
}
