using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Xunit;
using static QueryTree.Engine.Tests.EngineTestSupport;

namespace QueryTree.Engine.Tests
{
    /// <summary>
    /// Versioned saved definitions (<see cref="QuerySchema"/>, decision query-json-versioning):
    /// unversioned definitions are version 1 and run unchanged, upgrade steps run in order on
    /// read, and newer or malformed versions are refused.
    /// </summary>
    public class QuerySchemaTests
    {
        // ------------------------------------------------------------------ fixtures
        // Shapes of real saved reports (QueryDefinition column), against EngineTestSupport.Tables.

        /// <summary>Legacy jQuery builder (Scripts/main.js getQuery): GUID ids, canvas keys and column snapshots.</summary>
        public const string LegacyBuilderReport = @"{""Nodes"":[
            {""Type"":""Data Table"",""Id"":""5b1c1a8e-3d4f-4f7a-9a51-0c2e7d9b11aa"",""Name"":""employees"",""Top"":40,""Left"":40,""Table"":""employees"",""Columns"":[""ID"",""Name"",""DeptID"",""Hired"",""Active"",""Notes""],""ColumnTypes"":[""int"",""varchar"",""int"",""datetime"",""bit"",""xml""]},
            {""Type"":""Data Table"",""Id"":""9f0e2b77-6c1d-4e0a-8b3e-2a6d5c4f3e21"",""Name"":""departments"",""Top"":200,""Left"":40,""Table"":""departments"",""Columns"":[""ID"",""Name""],""ColumnTypes"":[""int"",""varchar""]},
            {""Type"":""Join"",""Id"":""c3d2e1f0-1a2b-4c3d-8e4f-5a6b7c8d9e0f"",""Name"":""Join 1"",""Top"":120,""Left"":260,""Inputs"":[""5b1c1a8e-3d4f-4f7a-9a51-0c2e7d9b11aa"",""9f0e2b77-6c1d-4e0a-8b3e-2a6d5c4f3e21""],""JoinType"":""LeftOuter"",""Table1Column"":""DeptID"",""Table2Column"":""ID"",""Columns"":[],""ColumnTypes"":[]},
            {""Type"":""Filter"",""Id"":""0a1b2c3d-4e5f-4a6b-9c7d-8e9f0a1b2c3d"",""Name"":""Filter 1"",""Top"":120,""Left"":480,""Inputs"":[""c3d2e1f0-1a2b-4c3d-8e4f-5a6b7c8d9e0f""],""FilterColumnIndex"":1,""Operator"":""StartsWith"",""FilterCompareColumnIndex"":"""",""FilterValue1"":""O'Br"",""CaseSensitive"":false,""Columns"":[],""ColumnTypes"":[]},
            {""Type"":""Sort"",""Id"":""1e2d3c4b-5a69-4788-97a6-b5c4d3e2f1a0"",""Name"":""Sort 1"",""Top"":120,""Left"":700,""Inputs"":[""0a1b2c3d-4e5f-4a6b-9c7d-8e9f0a1b2c3d""],""SortColumns"":[""Name""],""SortDirections"":[true],""Columns"":[],""ColumnTypes"":[]}
          ],""SelectedNodeId"":""1e2d3c4b-5a69-4788-97a6-b5c4d3e2f1a0""}";

        /// <summary>Legacy guided wizard (Scripts/simple.js): a summary plus the chart node it appended and selected.</summary>
        public const string LegacyWizardReport = @"{""Nodes"":[
            {""Type"":""Data Table"",""Id"":""7d6c5b4a-3928-4716-a5b4-c3d2e1f0a9b8"",""Name"":""employees"",""Top"":30,""Left"":30,""Table"":""employees"",""Columns"":[],""ColumnTypes"":[]},
            {""Type"":""Summarize"",""Id"":""2b3c4d5e-6f70-4182-93a4-b5c6d7e8f901"",""Name"":""Summarize 1"",""Top"":30,""Left"":250,""Inputs"":[""7d6c5b4a-3928-4716-a5b4-c3d2e1f0a9b8""],""GroupByColumnIndexes"":[2],""GroupByFunctions"":[""1""],""AggFunctions"":[""1""],""AggColumnIndexes"":[0],""Columns"":[],""ColumnTypes"":[]},
            {""Type"":""Line Chart"",""Id"":""e1f2a3b4-c5d6-47e8-89fa-0b1c2d3e4f50"",""Inputs"":[""2b3c4d5e-6f70-4182-93a4-b5c6d7e8f901""],""HorizontalAxis"":""DeptID"",""DataSeriesColumnIndexes"":[1],""Name"":""Line Chart 1"",""Top"":500,""Left"":500,""Columns"":[],""ColumnTypes"":[]}
          ],""SelectedNodeId"":""e1f2a3b4-c5d6-47e8-89fa-0b1c2d3e4f50""}";

        /// <summary>
        /// Legacy jQuery builder cross join ("Every possible combination"): its Join form kept both
        /// column dropdowns, which default to the first column, so the columns are saved but meaningless.
        /// </summary>
        public const string LegacyCrossJoinReport = @"{""Nodes"":[
            {""Type"":""Data Table"",""Id"":""4c3b2a19-0f8e-4d7c-9b6a-5e4d3c2b1a09"",""Name"":""employees"",""Top"":40,""Left"":40,""Table"":""employees"",""Columns"":[""ID"",""Name"",""DeptID"",""Hired"",""Active"",""Notes""],""ColumnTypes"":[""int"",""varchar"",""int"",""datetime"",""bit"",""xml""]},
            {""Type"":""Data Table"",""Id"":""8e7d6c5b-4a39-4281-b7c6-d5e4f3a2b1c0"",""Name"":""departments"",""Top"":200,""Left"":40,""Table"":""departments"",""Columns"":[""ID"",""Name""],""ColumnTypes"":[""int"",""varchar""]},
            {""Type"":""Join"",""Id"":""b2a1c0d9-e8f7-46a5-9b4c-3d2e1f0a9b8c"",""Name"":""Join 1"",""Top"":120,""Left"":260,""Inputs"":[""4c3b2a19-0f8e-4d7c-9b6a-5e4d3c2b1a09"",""8e7d6c5b-4a39-4281-b7c6-d5e4f3a2b1c0""],""JoinType"":""Cross"",""Table1Column"":""ID"",""Table2Column"":""ID"",""Columns"":[],""ColumnTypes"":[]}
          ],""SelectedNodeId"":""b2a1c0d9-e8f7-46a5-9b4c-3d2e1f0a9b8c""}";

        /// <summary>SPA visual builder (serializeDefinition, before SchemaVersion): base58 ids, a two-condition filter chain (Group).</summary>
        public const string SpaBuilderReport = @"{""Builder"":""visual"",""Nodes"":[
            {""Id"":""T4kQ9z"",""Type"":""Data Table"",""Name"":""employees"",""Left"":60,""Top"":60,""Table"":""employees""},
            {""Id"":""Fw2Lp8_c0"",""Type"":""Filter"",""Inputs"":[""T4kQ9z""],""Name"":""Filter (1)"",""Left"":210,""Top"":230,""FilterColumnIndex"":4,""Operator"":""EqualTo"",""FilterCompareColumnIndex"":null,""FilterValue1"":""1"",""CaseSensitive"":false,""Group"":""Fw2Lp8""},
            {""Id"":""Fw2Lp8"",""Type"":""Filter"",""Inputs"":[""Fw2Lp8_c0""],""Name"":""Filter"",""Left"":340,""Top"":230,""FilterColumnIndex"":1,""Operator"":""Contains"",""FilterCompareColumnIndex"":null,""FilterValue1"":""an"",""CaseSensitive"":false,""Group"":""Fw2Lp8""},
            {""Id"":""Sm7Hx3"",""Type"":""Summarize"",""Inputs"":[""Fw2Lp8""],""Name"":""Summarise"",""Left"":620,""Top"":230,""GroupByColumnIndexes"":[3],""GroupByFunctions"":[""2""],""AggFunctions"":[""1"",""5""],""AggColumnIndexes"":[0,0]}
          ],""SelectedNodeId"":""Sm7Hx3""}";

        /// <summary>SPA guided wizard: Builder/Wizard top-level keys next to the engine nodes.</summary>
        public const string SpaWizardReport = @"{""Builder"":""wizard"",""Wizard"":{""table"":""employees"",""related"":[""departments""],""columns"":[{""table"":""employees"",""column"":""Name""},{""table"":""departments"",""column"":""Name""}],""filters"":[],""groups"":[],""aggs"":[],""sorts"":[{""col"":{""table"":""employees"",""column"":""Name""},""desc"":false}]},""Nodes"":[
            {""Id"":""a1"",""Type"":""Data Table"",""Table"":""employees"",""Name"":""employees"",""Left"":60,""Top"":60},
            {""Id"":""a2"",""Type"":""Data Table"",""Table"":""departments"",""Name"":""departments"",""Left"":60,""Top"":230},
            {""Id"":""j1"",""Type"":""Join"",""Inputs"":[""a1"",""a2""],""JoinType"":""Inner"",""Table1Column"":""DeptID"",""Table2Column"":""ID"",""Name"":""Join"",""Left"":340,""Top"":60},
            {""Id"":""s1"",""Type"":""Select"",""Inputs"":[""j1""],""IncludedColumnIndexes"":[1,7],""ColumnAliases"":[null,""Department""],""Name"":""Select"",""Left"":620,""Top"":60},
            {""Id"":""o1"",""Type"":""Sort"",""Inputs"":[""s1""],""SortColumns"":[""Name""],""SortDirections"":[true],""Name"":""Sort"",""Left"":900,""Top"":60}
          ],""SelectedNodeId"":""o1""}";

        public static IEnumerable<object[]> Reports() =>
            from report in new[] { LegacyBuilderReport, LegacyWizardReport, LegacyCrossJoinReport, SpaBuilderReport, SpaWizardReport }
            from dialect in Dialects
            select new object[] { report, dialect };

        private static string Selected(string definition) => JsonNode.Parse(definition)!["SelectedNodeId"]!.GetValue<string>();

        private static string NodesOf(string definition) => JsonNode.Parse(definition)!["Nodes"]!.ToJsonString();

        // ------------------------------------------------------------------ unversioned = version 1

        [Theory]
        [MemberData(nameof(Reports))]
        public void UnversionedReport_RunsExactlyAsItsNodeListDid(string report, DatabaseType dialect)
        {
            var target = Selected(report);

            // What the Engine was given before versioning: the bare node list.
            var before = new Query(dialect, NodesOf(report), Tables);
            var asSaved = new Query(dialect, report, Tables);
            var upgraded = new Query(dialect, QuerySchema.UpgradeToJson(report), Tables);

            Assert.Equal(before.GetSql(target), asSaved.GetSql(target));
            Assert.Equal(before.GetSql(target), upgraded.GetSql(target));
            Assert.Equal(before.GetCommand(target).Sql, asSaved.GetCommand(target).Sql);
            Assert.Equal(before.GetRowCountSql(target), asSaved.GetRowCountSql(target));
        }

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void LegacyCrossJoinReport_StillLoads_AsATrueCrossJoin(DatabaseType dialect)
        {
            var query = new Query(dialect, LegacyCrossJoinReport, Tables);
            var target = Selected(LegacyCrossJoinReport);

            var sql = query.GetCommand(target).Sql;
            Assert.Contains("CROSS JOIN", sql);
            Assert.DoesNotContain(" ON ", sql);
            Assert.True(Node(query, target).IsConfigured());

            // The stale columns it carries make no difference: same SQL without them.
            var withoutColumns = LegacyCrossJoinReport.Replace(@"""Table1Column"":""ID"",""Table2Column"":""ID"",", "");
            Assert.NotEqual(LegacyCrossJoinReport, withoutColumns);
            Assert.Equal(sql, new Query(dialect, withoutColumns, Tables).GetCommand(target).Sql);
        }

        [Theory]
        [InlineData(LegacyBuilderReport)]
        [InlineData(LegacyWizardReport)]
        [InlineData(LegacyCrossJoinReport)]
        [InlineData(SpaBuilderReport)]
        [InlineData(SpaWizardReport)]
        public void Upgrade_StampsTheCurrentVersionFirst_AndKeepsEverythingElse(string report)
        {
            var original = JsonNode.Parse(report)!.AsObject();
            var upgraded = QuerySchema.Upgrade(report);

            Assert.Equal(QuerySchema.VersionKey, upgraded.First().Key);
            Assert.Equal(QuerySchema.CurrentVersion, upgraded[QuerySchema.VersionKey]!.GetValue<int>());
            Assert.Equal(original.Select(kv => kv.Key), upgraded.Skip(1).Select(kv => kv.Key)); // Builder, Wizard, Nodes, SelectedNodeId in order
            foreach (var kv in original)
                Assert.True(JsonNode.DeepEquals(kv.Value, upgraded[kv.Key]), kv.Key + " changed");

            // idempotent: reading a saved (current) definition again changes nothing
            Assert.Equal(QuerySchema.UpgradeToJson(report), QuerySchema.UpgradeToJson(QuerySchema.UpgradeToJson(report)));
        }

        [Fact]
        public void BareNodeList_IsTheNodesOfAVersion1Definition()
        {
            var upgraded = QuerySchema.Upgrade(NodesOf(SpaWizardReport));

            Assert.Equal(new[] { QuerySchema.VersionKey, QuerySchema.NodesKey }, upgraded.Select(kv => kv.Key));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(NodesOf(SpaWizardReport)), upgraded[QuerySchema.NodesKey]));
        }

        [Fact]
        public void ExplicitVersion1_IsTheSameAsNoVersion()
        {
            var stamped = JsonNode.Parse(SpaWizardReport)!.AsObject();
            stamped[QuerySchema.VersionKey] = 1;
            var nullVersion = JsonNode.Parse(SpaWizardReport)!.AsObject();
            nullVersion[QuerySchema.VersionKey] = null;

            Assert.Equal(QuerySchema.UpgradeToJson(SpaWizardReport), QuerySchema.UpgradeToJson(stamped.ToJsonString()));
            Assert.Equal(QuerySchema.UpgradeToJson(SpaWizardReport), QuerySchema.UpgradeToJson(nullVersion.ToJsonString()));
        }

        [Fact]
        public void UpgradeToJson_KeepsNonAsciiReadable()
        {
            var json = QuerySchema.UpgradeToJson(@"{""Nodes"":[],""Wizard"":{""title"":""Zoë's <日本> & co""}}");
            Assert.Equal(@"{""SchemaVersion"":1,""Nodes"":[],""Wizard"":{""title"":""Zoë's <日本> & co""}}", json);
        }

        // ------------------------------------------------------------------ upgrade steps

        /// <summary>Three-version schema: v1 -> v2 renames "Table" to "TableName", v2 -> v3 records itself.</summary>
        private static readonly IReadOnlyList<QuerySchemaUpgrade> TestSteps = new QuerySchemaUpgrade[]
        {
            def =>
            {
                foreach (var node in def[QuerySchema.NodesKey]!.AsArray().OfType<JsonObject>())
                {
                    if (node.Remove("Table", out var table)) node["TableName"] = table;
                }
                Log(def, "1->2");
            },
            def => Log(def, "2->3"),
        };

        private static void Log(JsonObject def, string step)
        {
            if (!(def["Steps"] is JsonArray steps)) def["Steps"] = steps = new JsonArray();
            steps.Add(step);
        }

        private static JsonObject UpgradeWithTestSteps(string json) => QuerySchema.Upgrade(JsonNode.Parse(json), TestSteps);

        private static string[] StepsRun(JsonObject def) =>
            def["Steps"] is JsonArray a ? a.Select(s => s!.GetValue<string>()).ToArray() : new string[0];

        [Theory]
        [InlineData(LegacyBuilderReport)]
        [InlineData(LegacyWizardReport)]
        [InlineData(LegacyCrossJoinReport)]
        [InlineData(SpaBuilderReport)]
        [InlineData(SpaWizardReport)]
        public void UnversionedReport_RunsEveryStepInOrder(string report)
        {
            var upgraded = UpgradeWithTestSteps(report);

            Assert.Equal(3, upgraded[QuerySchema.VersionKey]!.GetValue<int>());
            Assert.Equal(new[] { "1->2", "2->3" }, StepsRun(upgraded));
            var tables = upgraded[QuerySchema.NodesKey]!.AsArray().OfType<JsonObject>().Where(n => (string)n["Type"]! == "Data Table").ToList();
            Assert.NotEmpty(tables);
            Assert.All(tables, t => { Assert.Null(t["Table"]); Assert.NotNull(t["TableName"]); });
            Assert.Equal(Selected(report), (string)upgraded["SelectedNodeId"]!);
            Assert.Equal((string)JsonNode.Parse(report)!["Builder"], (string)upgraded["Builder"]);
        }

        [Fact]
        public void StepsStartAtTheDefinitionsVersion()
        {
            Assert.Equal(new[] { "2->3" }, StepsRun(UpgradeWithTestSteps(@"{""SchemaVersion"":2,""Nodes"":[{""Id"":""a"",""Type"":""Data Table"",""Table"":""t""}]}")));
            Assert.Empty(StepsRun(UpgradeWithTestSteps(@"{""SchemaVersion"":3,""Nodes"":[]}")));
            Assert.Equal(new[] { "1->2", "2->3" }, StepsRun(UpgradeWithTestSteps(@"[{""Id"":""a"",""Type"":""Data Table"",""Table"":""t""}]")));
        }

        [Fact]
        public void Upgrade_DoesNotModifyItsInput()
        {
            var input = JsonNode.Parse(SpaWizardReport)!;
            QuerySchema.Upgrade(input, TestSteps);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(SpaWizardReport), input));
        }

        [Theory]
        [InlineData(@"{""SchemaVersion"":4,""Nodes"":[]}", "newer version")]
        [InlineData(@"{""SchemaVersion"":0,""Nodes"":[]}", "whole number")]
        [InlineData(@"{""SchemaVersion"":-1,""Nodes"":[]}", "whole number")]
        [InlineData(@"{""SchemaVersion"":1.5,""Nodes"":[]}", "whole number")]
        [InlineData(@"{""SchemaVersion"":""2"",""Nodes"":[]}", "whole number")]
        [InlineData(@"{""SchemaVersion"":[2],""Nodes"":[]}", "whole number")]
        [InlineData(@"""text""", "JSON object or a list of nodes")]
        [InlineData(@"42", "JSON object or a list of nodes")]
        [InlineData(@"null", "JSON object or a list of nodes")]
        public void UnreadableVersion_IsRefused(string json, string message)
        {
            var ex = Assert.Throws<QueryDefinitionException>(() => UpgradeWithTestSteps(json));
            Assert.Contains(message, ex.Message);
        }

        // ------------------------------------------------------------------ the shipped schema

        [Fact]
        public void CurrentVersion_IsOneMoreThanTheNumberOfSteps()
        {
            Assert.Equal(QuerySchema.Steps.Count + 1, QuerySchema.CurrentVersion);
        }

        [Fact]
        public void SpaWritesTheCurrentVersion()
        {
            // Web/Client/src/lib/graph.ts SCHEMA_VERSION must follow QuerySchema.CurrentVersion.
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "QueryTree.sln"))) dir = dir.Parent;
            Assert.NotNull(dir);
            var graph = File.ReadAllText(Path.Combine(dir!.FullName, "Web", "Client", "src", "lib", "graph.ts"));
            var match = Regex.Match(graph, @"export const SCHEMA_VERSION = (\d+);");
            Assert.True(match.Success, "SCHEMA_VERSION not found in graph.ts");
            Assert.Equal(QuerySchema.CurrentVersion, int.Parse(match.Groups[1].Value));
        }

        [Theory]
        [MemberData(nameof(AllDialects), MemberType = typeof(EngineTestSupport))]
        public void Query_RefusesADefinitionFromANewerQueryTree(DatabaseType dialect)
        {
            var newer = JsonNode.Parse(SpaWizardReport)!.AsObject();
            newer[QuerySchema.VersionKey] = QuerySchema.CurrentVersion + 1;

            var ex = Assert.Throws<QueryDefinitionException>(() => new Query(dialect, newer.ToJsonString(), Tables));
            Assert.Contains("newer version of QueryTree", ex.Message);
        }

        [Fact]
        public void Query_RefusesAWrapperWithoutNodes()
        {
            Assert.Throws<QueryDefinitionException>(() => new Query(DatabaseType.PostgreSQL, @"{""SelectedNodeId"":""a""}", Tables));
            Assert.Throws<QueryDefinitionException>(() => new Query(DatabaseType.PostgreSQL, "not json", Tables));
        }

        [Theory]
        [InlineData(@"{""Nodes"":[]}", null)]
        [InlineData(@"{""SchemaVersion"":1,""Nodes"":[]}", null)]
        [InlineData(@"{""SchemaVersion"":null,""Nodes"":[]}", null)]
        [InlineData(@"{""SchemaVersion"":2,""Nodes"":[]}", "newer version of QueryTree")]
        [InlineData(@"{""SchemaVersion"":""1"",""Nodes"":[]}", "whole number")]
        public void ValidateDefinition_ChecksTheVersion(string json, string message)
        {
            var error = QueryDefinitionValidator.ValidateDefinition(json);
            if (message == null) Assert.Null(error);
            else Assert.Contains(message, error);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[1,2,3]")]
        [InlineData(@"{""SchemaVersion"":99,""Nodes"":[]}")]
        [InlineData(@"{""Nodes"":[],""Nodes"":[]}")]
        public void TryUpgradeToJson_LeavesUnreadableDefinitionsAlone(string json)
        {
            Assert.Null(QuerySchema.TryUpgradeToJson(json));
        }
    }
}
