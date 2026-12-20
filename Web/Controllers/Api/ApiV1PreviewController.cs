using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Live preview for the report builders: runs an unsaved node graph against a
    /// connection and returns a page of results plus the SQL the engine generated.
    /// </summary>
    [Tags("Reports")]
    public sealed class ApiV1PreviewController : ApiV1Controller
    {
        private const int MaxPreviewRows = 1000;
        private readonly DbManager _dbManager;
        private readonly ILogger<ApiV1PreviewController> _logger;

        public ApiV1PreviewController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            DbManager dbManager,
            ILogger<ApiV1PreviewController> logger)
            : base(dbContext, userManager)
        {
            _dbManager = dbManager;
            _logger = logger;
        }

        /// <summary>
        /// POST /api/v1/connections/{id}/preview — body: { nodes: [...], nodeId, start?, length?, sqlOnly?, schemaVersion? }.
        /// Only users who can build reports on the connection may run arbitrary graphs.
        /// Graph problems are 400 validation errors; database failures are 502 upstream errors.
        /// </summary>
        [HttpPost("/api/v1/connections/{id:int}/preview")]
        [ProducesResponseType<PreviewResultsDto>(StatusCodes.Status200OK)]
        [ApiErrors(StatusCodes.Status502BadGateway)]
        public IActionResult Preview(int id, [FromBody] PreviewRequest request)
        {
            var connection = LoadConnection(id, DatabaseAccess.BuildReports);
            if (connection == null) return ResourceNotFound();

            if (request.Nodes.ValueKind != JsonValueKind.Array || request.Nodes.GetArrayLength() == 0)
                return Validation("nodes must be a non-empty array of node definitions.", "nodes");

            if (string.IsNullOrWhiteSpace(request.NodeId))
                return Validation("nodeId is required.", "nodeId");

            // Node ids become unquoted SQL aliases: refuse unsafe or clashing ids up front.
            if (QueryTree.Engine.QueryDefinitionValidator.ValidateNodes(request.Nodes) is string nodesError)
                return Validation(nodesError, "nodes");

            // Run as a definition wrapper so the Engine upgrades nodes written in an older
            // SchemaVersion (none given = version 1, like any unversioned definition).
            var definition = new System.Text.Json.Nodes.JsonObject
            {
                [QueryTree.Engine.QuerySchema.VersionKey] = request.SchemaVersion ?? 1,
                [QueryTree.Engine.QuerySchema.NodesKey] = System.Text.Json.Nodes.JsonNode.Parse(request.Nodes.GetRawText()),
            };
            if (request.SchemaVersion.HasValue
                && QueryTree.Engine.QueryDefinitionValidator.ValidateDefinition(definition.ToJsonString()) is string versionError)
            {
                return Validation(versionError, "schemaVersion");
            }
            var definitionJson = definition.ToJsonString();
            if (request.Nodes.EnumerateArray().Any(n =>
                    n.ValueKind == JsonValueKind.Object &&
                    n.TryGetProperty("Id", out var nid) &&
                    nid.ValueKind == JsonValueKind.String &&
                    nid.GetString() == request.NodeId) == false)
            {
                return Validation("nodeId does not match any node in the graph.", "nodeId");
            }

            int start = Math.Max(0, request.Start ?? 0);
            int length = Math.Clamp(request.Length ?? 100, 0, MaxPreviewRows);

            // Compiling the SQL needs the database model (table/column metadata). If that can't
            // be read the database is unreachable: an upstream failure, not the user's graph.
            if (_dbManager.GetDbModel(connection) == null)
                return Upstream("Could not connect to the database to read its tables.");

            // Build the SQL first: a graph the engine can't compile is the user's to fix
            // (validation), not a database failure.
            string sql;
            try
            {
                // Shown to the user, so without the preview's paging clause.
                sql = _dbManager.GetSql(connection, definitionJson, request.NodeId, null, null);
            }
            catch (QueryTree.Engine.QueryDefinitionException ex)
            {
                // e.g. a table that isn't in the database's schema
                return Validation(ex.Message, "nodes");
            }
            catch (Exception ex)
            {
                _logger.LogInformation(ex, "Preview graph for connection {ConnectionId} could not be compiled", id);
                return Validation("This step isn't fully configured yet — check the highlighted node's settings.", "nodes");
            }

            if (request.SqlOnly)
            {
                return Ok(new PreviewResultsDto("ok", new(), new(), new(), 0, sql, 0));
            }

            var stopwatch = Stopwatch.StartNew();
            var data = _dbManager.GetData(connection, definitionJson, request.NodeId, start, length);
            stopwatch.Stop();

            if (data.Status != "ok") return Upstream(data.ErrorText);

            return Ok(PreviewResultsDto.From(data, sql, stopwatch.ElapsedMilliseconds));
        }
    }
}
