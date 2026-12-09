using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QueryTree.Engine
{
    /// <summary>
    /// One upgrade step: rewrites a definition wrapper (<c>{ "Nodes": [...], … }</c>) of version N,
    /// in place, into version N+1. It must not touch <see cref="QuerySchema.VersionKey"/>.
    /// </summary>
    public delegate void QuerySchemaUpgrade(JsonObject definition);

    /// <summary>
    /// Versions of the saved query definition (decision <c>query-json-versioning</c>).
    /// <para>
    /// A saved definition is a wrapper object: <c>{ "SchemaVersion": 1, "Nodes": [...],
    /// "SelectedNodeId": "...", … }</c>, with any other top-level keys (the SPA's <c>Builder</c> /
    /// <c>Wizard</c>) kept as they are. A definition without <c>SchemaVersion</c> (everything
    /// saved before versioning, including the legacy jQuery UI's reports) is version 1, and a
    /// bare node list (<c>[...]</c>, as preview and the legacy cache API sent) is the
    /// <c>Nodes</c> of a version 1 definition.
    /// </para>
    /// <para>
    /// Reading a definition runs the upgrade steps from its version to <see cref="CurrentVersion"/>
    /// before the node graph is built, so the Engine (and scheduled reports) can run any old
    /// definition. The API saves the upgraded form. Stored reports are never rewritten in bulk.
    /// </para>
    /// </summary>
    public static class QuerySchema
    {
        public const string VersionKey = "SchemaVersion";
        public const string NodesKey = "Nodes";

        /// <summary>
        /// Upgrade steps in order: <c>Steps[i]</c> turns version <c>i + 1</c> into <c>i + 2</c>.
        /// Append a step (with fixtures of real reports in <c>Tests/QuerySchemaTests.cs</c>) when
        /// an engine change alters the meaning of saved settings; never edit a released step.
        /// </summary>
        internal static readonly IReadOnlyList<QuerySchemaUpgrade> Steps = Array.Empty<QuerySchemaUpgrade>();

        /// <summary>The version the API writes on save (one more than the number of steps).</summary>
        public static int CurrentVersion => Steps.Count + 1;

        private static readonly JsonSerializerOptions WriteOptions = new JsonSerializerOptions
        {
            // Stored as text and only ever parsed as JSON: keep non-ASCII names readable.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>
        /// Parses <paramref name="definitionJson"/> (a wrapper object or a bare node list) and
        /// upgrades it to <see cref="CurrentVersion"/>. Throws <see cref="QueryDefinitionException"/>
        /// for text that isn't JSON or a version this Engine can't read.
        /// </summary>
        public static JsonObject Upgrade(string definitionJson)
        {
            JsonNode root;
            try
            {
                root = JsonNode.Parse(definitionJson ?? "");
            }
            catch (JsonException)
            {
                throw new QueryDefinitionException("The report definition must be valid JSON.");
            }
            catch (ArgumentException)
            {
                throw new QueryDefinitionException("The report definition must not repeat a property name.");
            }
            return Upgrade(root);
        }

        /// <summary>As <see cref="Upgrade(string)"/>, for parsed JSON. The input is not modified.</summary>
        public static JsonObject Upgrade(JsonNode definition) => Upgrade(definition, Steps);

        internal static JsonObject Upgrade(JsonNode definition, IReadOnlyList<QuerySchemaUpgrade> steps)
        {
            try
            {
                return UpgradeCore(definition, steps);
            }
            catch (ArgumentException)
            {
                // System.Text.Json builds a JsonObject's property table lazily and rejects a
                // repeated property name then (JsonDocument accepts it).
                throw new QueryDefinitionException("The report definition must not repeat a property name.");
            }
        }

        private static JsonObject UpgradeCore(JsonNode definition, IReadOnlyList<QuerySchemaUpgrade> steps)
        {
            JsonObject wrapper;
            if (definition is JsonArray nodes)
                wrapper = new JsonObject { [NodesKey] = nodes.DeepClone() };
            else if (definition is JsonObject obj)
            {
                try
                {
                    wrapper = (JsonObject)obj.DeepClone();
                }
                catch (ArgumentException)
                {
                    // DeepClone rejects a repeated property name (JsonDocument accepts it).
                    throw new QueryDefinitionException("The report definition must not repeat a property name.");
                }
            }
            else
                throw new QueryDefinitionException("The report definition must be a JSON object or a list of nodes.");

            int latest = steps.Count + 1;
            var error = VersionError(wrapper[VersionKey], latest, out int version);
            if (error != null) throw new QueryDefinitionException(error);

            wrapper.Remove(VersionKey);
            for (int v = version; v < latest; v++)
                steps[v - 1](wrapper);

            // SchemaVersion first, then everything else in its original order.
            var result = new JsonObject { [VersionKey] = latest };
            foreach (var key in wrapper.Select(kv => kv.Key).ToList())
            {
                var value = wrapper[key];
                wrapper.Remove(key);
                result[key] = value;
            }
            return result;
        }

        /// <summary>
        /// <paramref name="definitionJson"/> upgraded to <see cref="CurrentVersion"/>, as JSON text
        /// (what the API stores on save). Throws like <see cref="Upgrade(string)"/>.
        /// </summary>
        public static string UpgradeToJson(string definitionJson) => Upgrade(definitionJson).ToJsonString(WriteOptions);

        /// <summary>
        /// A stored definition object upgraded to <see cref="CurrentVersion"/> (as JSON text), or
        /// null when it can't be: not JSON, not an object, or a version this Engine can't read.
        /// The API serves definitions this way so clients only ever see the current version.
        /// </summary>
        public static string TryUpgradeToJson(string definitionJson)
        {
            if (string.IsNullOrWhiteSpace(definitionJson)) return null;
            try
            {
                return JsonNode.Parse(definitionJson) is JsonObject obj ? Upgrade(obj).ToJsonString(WriteOptions) : null;
            }
            catch (JsonException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (QueryDefinitionException)
            {
                return null;
            }
        }

        /// <summary>Null when <paramref name="value"/> is a readable <c>SchemaVersion</c>, otherwise a message for the user.</summary>
        internal static string VersionError(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Null || value.ValueKind == JsonValueKind.Undefined) return null;
            return VersionError(JsonNode.Parse(value.GetRawText()), CurrentVersion, out _);
        }

        private static string VersionError(JsonNode value, int latest, out int version)
        {
            version = 1;
            if (value == null) return null; // missing or null: version 1

            if (value is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue(out long number) && number >= 1)
            {
                if (number > latest)
                    return $"This report was saved by a newer version of QueryTree (definition version {number}; this version reads up to {latest}).";
                version = (int)number;
                return null;
            }

            return $"{VersionKey} must be a whole number from 1 to {latest}.";
        }
    }
}
