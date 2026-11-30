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
    /// Replaces the legacy /api/cache round-trip (store graph, then fetch by node).
    /// </summary>
    public sealed class ApiV1PreviewController : ApiV1Controller
    {
        private const int MaxPreviewRows = 1000;
        private readonly ILogger<ApiV1PreviewController> _logger;

        public ApiV1PreviewController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager,
            ILogger<ApiV1PreviewController> logger)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
            _logger = logger;
        }

        /// <summary>
        /// POST /api/v1/connections/{id}/preview — body: { nodes: [...], nodeId, start?, length? }.
        /// Only users who can build reports on the connection may run arbitrary graphs.
        /// Graph problems are 400 validation errors; database failures are 502 upstream errors.
        /// </summary>
        [HttpPost("/api/v1/connections/{id:int}/preview")]
        public IActionResult Preview(int id, [FromBody] PreviewRequest request)
        {
            if (CurrentUser == null) return Unauthorized();

            var connection = Db.DatabaseConnections
                .Include(d => d.Organisation)
                .Include(d => d.SshKeyFile)
                .FirstOrDefault(d => d.DatabaseConnectionID == id);
            if (connection == null || UserCanModifyQuery(connection) == false)
                return ResourceNotFound();

            if (request.Nodes.ValueKind != JsonValueKind.Array || request.Nodes.GetArrayLength() == 0)
                return Validation("nodes must be a non-empty array of node definitions.", "nodes");

            if (string.IsNullOrWhiteSpace(request.NodeId))
                return Validation("nodeId is required.", "nodeId");

            var nodes = request.Nodes.GetRawText();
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
            if (DbMgr.GetDbModel(connection) == null)
            {
                return new ObjectResult(ApiConventions.Envelope(
                    ApiConventions.UpstreamError,
                    "Could not connect to the database to read its tables."))
                {
                    StatusCode = StatusCodes.Status502BadGateway
                };
            }

            // Build the SQL first: a graph the engine can't compile is the user's to fix
            // (validation), not a database failure.
            string sql;
            try
            {
                // Shown to the user, so without the preview's paging clause.
                sql = DbMgr.GetSql(connection, nodes, request.NodeId, null, null);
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
            var data = DbMgr.GetData(connection, nodes, request.NodeId, start, length);
            stopwatch.Stop();

            if (data.Status != "ok")
            {
                return new ObjectResult(ApiConventions.Envelope(
                    ApiConventions.UpstreamError,
                    data.ErrorText ?? "The query could not be executed."))
                {
                    StatusCode = StatusCodes.Status502BadGateway
                };
            }

            return Ok(new PreviewResultsDto(
                data.Status,
                data.Columns.ToList(),
                data.ColumnTypes.ToList(),
                data.Rows.ToList(),
                data.RowCount,
                sql,
                stopwatch.ElapsedMilliseconds));
        }
    }
}
