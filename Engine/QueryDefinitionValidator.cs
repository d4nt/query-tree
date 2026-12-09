using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace QueryTree.Engine
{
    /// <summary>A node graph the Engine refuses to turn into SQL (unsafe ids, unknown table, …).</summary>
    public sealed class QueryDefinitionException : Exception
    {
        public QueryDefinitionException(string message) : base(message) { }
    }

    /// <summary>
    /// Rules for node ids. Ids end up in <b>unquoted</b> SQL aliases (<c>node_&lt;id&gt;</c>,
    /// <c>table_&lt;id&gt;</c>, <c>node_&lt;id&gt;_with_row_num</c>; '-' becomes '_'), so they must be
    /// identifier-safe and distinct once case is folded (PostgreSQL folds unquoted names;
    /// SQL Server collations are usually case-insensitive) and '-' is mapped to '_'.
    /// The Engine enforces this when it builds a query; the API checks it on save and preview.
    /// </summary>
    public static class QueryDefinitionValidator
    {
        /// <summary>Longest id: PostgreSQL truncates names at 63 bytes and "node_" + "_with_row_num" take 18.</summary>
        public const int MaxNodeIdLength = 40;

        private static readonly Regex SafeId = new Regex(@"\A[A-Za-z0-9_-]+\z", RegexOptions.CultureInvariant); // \z: "$" would accept a trailing "\n"

        /// <summary>True when <paramref name="id"/> can be written into an unquoted SQL alias.</summary>
        public static bool IsSafeNodeId(string id)
        {
            return !string.IsNullOrEmpty(id)
                && id.Length <= MaxNodeIdLength
                && SafeId.IsMatch(id)
                && !NormalizeNodeId(id).EndsWith("_with_row_num", StringComparison.Ordinal);
        }

        /// <summary>The form two ids are compared in: what the database sees after folding.</summary>
        public static string NormalizeNodeId(string id) => id.Replace("-", "_").ToLowerInvariant();

        /// <summary>
        /// Checks the ids of a list of node definitions (the Engine's node JSON array).
        /// Returns null when they are fine, otherwise a message for the user.
        /// </summary>
        public static string ValidateNodes(JsonElement nodes)
        {
            if (nodes.ValueKind != JsonValueKind.Array)
                return "Nodes must be an array of node definitions.";

            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var node in nodes.EnumerateArray())
            {
                if (node.ValueKind != JsonValueKind.Object)
                    return "Each node must be an object.";

                if (!node.TryGetProperty("Id", out var idElement) || idElement.ValueKind != JsonValueKind.String)
                    return "Each node needs a string Id.";

                var error = CheckId(idElement.GetString(), seen);
                if (error != null) return error;
            }

            return null;
        }

        /// <summary>As <see cref="ValidateNodes(JsonElement)"/>, from JSON text.</summary>
        public static string ValidateNodes(string nodesJson)
        {
            try
            {
                using var doc = JsonDocument.Parse(nodesJson ?? "");
                return ValidateNodes(doc.RootElement);
            }
            catch (JsonException)
            {
                return "Nodes must be valid JSON.";
            }
        }

        /// <summary>
        /// Checks a saved report definition (<c>{ "Nodes": [...], "SelectedNodeId": "...", … }</c>).
        /// Returns null when it is fine, otherwise a message for the user.
        /// </summary>
        public static string ValidateDefinition(string definitionJson)
        {
            try
            {
                using var doc = JsonDocument.Parse(definitionJson ?? "");
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return "The report definition must be a JSON object.";

                if (root.TryGetProperty(QuerySchema.VersionKey, out var version)
                    && QuerySchema.VersionError(version) is string versionError)
                {
                    return versionError;
                }

                if (root.TryGetProperty("Nodes", out var nodes))
                {
                    var error = ValidateNodes(nodes);
                    if (error != null) return error;
                }

                if (root.TryGetProperty("SelectedNodeId", out var selected)
                    && selected.ValueKind != JsonValueKind.String
                    && selected.ValueKind != JsonValueKind.Null)
                {
                    return "SelectedNodeId must be a string.";
                }

                // JsonDocument tolerates a repeated property name; the upgrade (and so a save) doesn't.
                try
                {
                    QuerySchema.Upgrade(definitionJson);
                }
                catch (QueryDefinitionException ex)
                {
                    return ex.Message;
                }

                return null;
            }
            catch (JsonException)
            {
                return "The report definition must be valid JSON.";
            }
        }

        internal static void EnsureValid(IEnumerable<Dictionary<string, object>> nodeSettings)
        {
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var settings in nodeSettings)
            {
                if (settings == null)
                    throw new QueryDefinitionException("Each node must be an object.");

                settings.TryGetValue("Id", out var id);
                if (!(id is string idText))
                    throw new QueryDefinitionException("Each node needs a string Id.");

                var error = CheckId(idText, seen);
                if (error != null) throw new QueryDefinitionException(error);
            }
        }

        private static string CheckId(string id, Dictionary<string, string> seen)
        {
            if (!IsSafeNodeId(id))
                return $"Node id '{Truncate(id)}' is not allowed: use 1-{MaxNodeIdLength} letters, digits, '-' or '_'.";

            var key = NormalizeNodeId(id);
            if (seen.TryGetValue(key, out var other))
                return $"Node ids '{other}' and '{id}' clash: ids must be unique ignoring case (and '-' vs '_').";

            seen[key] = id;
            return null;
        }

        private static string Truncate(string id)
        {
            if (id == null) return "";
            return id.Length <= 60 ? id : id.Substring(0, 60) + "…";
        }
    }
}
