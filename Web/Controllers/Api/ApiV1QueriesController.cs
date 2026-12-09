using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Query CRUD plus result retrieval/export.
    /// A "query" is a saved node-graph definition (Engine JSON) bound to a database connection.
    /// </summary>
    public sealed class ApiV1QueriesController : ApiV1Controller
    {
        /// <summary>Most rows one results request returns (use start/length to page through more).</summary>
        public const int MaxResultRows = 5000;
        private const int DefaultResultRows = 100;

        private static readonly ConvertManager ConvertManager = new();
        private readonly DbManager _dbManager;

        public ApiV1QueriesController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            DbManager dbManager)
            : base(dbContext, userManager)
        {
            _dbManager = dbManager;
        }

        // --------------------------------------------------------------------- list

        [HttpGet("/api/v1/connections/{id:int}/queries")]
        public IActionResult List(int id)
        {
            var connection = LoadConnection(id, DatabaseAccess.View, q => q
                .Include(d => d.Queries).ThenInclude(q => q.ScheduledReport)
                .Include(d => d.Queries).ThenInclude(q => q.CreatedBy)
                .Include(d => d.Queries).ThenInclude(q => q.LastEditedBy));
            if (connection == null) return ResourceNotFound();

            return Ok((connection.Queries ?? new List<Query>())
                .OrderByDescending(q => q.LastEditedOn)
                .Select(QueryDto.From)
                .ToList());
        }

        // ------------------------------------------------------------------- create

        [HttpPost("/api/v1/queries")]
        public IActionResult Create([FromBody] QueryCreateRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return Validation("name is required.", "name");

            var connection = LoadConnection(request.ConnectionId, DatabaseAccess.BuildReports);
            if (connection == null) return ResourceNotFound();

            if (DefinitionError(request.QueryDefinition) is string definitionError)
                return Validation(definitionError, "queryDefinition");

            var query = new Query
            {
                DatabaseConnectionID = connection.DatabaseConnectionID,
                Name = request.Name,
                Description = request.Description,
                QueryDefinition = Latest(request.QueryDefinition),
                CreatedBy = Me,
                LastEditedBy = Me,
                CreatedOn = DateTime.Now,
                LastEditedOn = DateTime.Now,
                IsSimpleQuery = false
            };

            Db.Queries.Add(query);
            Db.SaveChanges();

            return CreatedAtAction(nameof(Detail), new { id = query.QueryID }, QueryDto.From(query));
        }

        // ------------------------------------------------------------------- detail

        [HttpGet("/api/v1/queries/{id:int}")]
        public IActionResult Detail(int id)
        {
            var query = LoadQuery(id, DatabaseAccess.View);
            if (query == null) return ResourceNotFound();

            return Ok(QueryDto.From(query));
        }

        // ------------------------------------------------------------------- update

        [HttpPut("/api/v1/queries/{id:int}")]
        public IActionResult Update(int id, [FromBody] QueryUpdateRequest request)
        {
            var query = LoadQuery(id, DatabaseAccess.BuildReports);
            if (query == null) return ResourceNotFound();

            if (string.IsNullOrWhiteSpace(request.Name))
                return Validation("name is required.", "name");

            if (DefinitionError(request.QueryDefinition) is string definitionError)
                return Validation(definitionError, "queryDefinition");

            query.Name = request.Name;
            query.Description = request.Description;
            if (request.QueryDefinition != null)
            {
                query.QueryDefinition = Latest(request.QueryDefinition);
            }
            query.LastEditedBy = Me;
            query.LastEditedOn = DateTime.Now;
            Db.SaveChanges();

            return Ok(QueryDto.From(query));
        }

        // -------------------------------------------------------------------- delete

        [HttpDelete("/api/v1/queries/{id:int}")]
        public IActionResult Delete(int id)
        {
            var query = LoadQuery(id, DatabaseAccess.BuildReports);
            if (query == null) return ResourceNotFound();

            Db.Queries.Remove(query);
            Db.SaveChanges();

            return NoContent();
        }

        // -------------------------------------------------------------------- results

        [HttpGet("/api/v1/queries/{id:int}/results")]
        public IActionResult Results(int id, [FromQuery] int? start, [FromQuery] int? length)
        {
            var query = LoadQuery(id, DatabaseAccess.View);
            if (query == null) return ResourceNotFound();

            if (!TryRunQuery(query, Math.Max(0, start ?? 0), Math.Clamp(length ?? DefaultResultRows, 0, MaxResultRows), out var data, out var failure))
                return failure;

            return Ok(QueryResultsDto.From(data));
        }

        // --------------------------------------------------------------------- export

        [HttpGet("/api/v1/queries/{id:int}/export")]
        public IActionResult Export(int id)
        {
            var query = LoadQuery(id, DatabaseAccess.View);
            if (query == null) return ResourceNotFound();

            if (!TryRunQuery(query, null, null, out var data, out var failure))
                return failure;

            var xlsx = ConvertManager.ToExcel(data);
            return File(xlsx, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "export.xlsx");
        }

        // --------------------------------------------------------------------- helpers

        /// <summary>
        /// Why a definition sent for saving is unacceptable (null when it's fine, or absent):
        /// it must be a JSON object whose node ids are identifier-safe and unique ignoring case,
        /// because the Engine writes them into unquoted SQL aliases.
        /// </summary>
        private static string? DefinitionError(string? definition)
            => string.IsNullOrWhiteSpace(definition) ? null : Engine.QueryDefinitionValidator.ValidateDefinition(definition);

        /// <summary>
        /// A definition that passed <see cref="DefinitionError"/>, upgraded to the current
        /// <c>SchemaVersion</c> for storing: saves always write the latest version.
        /// </summary>
        private static string? Latest(string? definition)
            => string.IsNullOrWhiteSpace(definition) ? definition : Engine.QuerySchema.UpgradeToJson(definition);

        /// <summary>
        /// Runs a saved query. On failure <paramref name="failure"/> is the error response:
        /// 422 <c>invalid_definition</c> when the saved definition can't be run at all (a
        /// stored-data problem), 502 <c>upstream_error</c> when the database rejected the query.
        /// </summary>
        private bool TryRunQuery(Query query, int? start, int? length, out QueryResponse data, out IActionResult failure)
        {
            data = null!;
            failure = null!;

            // Upgraded to the current SchemaVersion first (a definition without one is version 1),
            // exactly as the Engine will read it.
            JsonObject? definition = null;
            string? nodes = null, selectedNodeId = null;
            if (!string.IsNullOrWhiteSpace(query.QueryDefinition))
            {
                JsonNode? parsed = null;
                try
                {
                    parsed = JsonNode.Parse(query.QueryDefinition);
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
                        failure = InvalidDefinition("This report's saved definition can't be run: " + ex.Message);
                        return false;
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
                failure = InvalidDefinition("This report's saved definition is missing or unreadable. Open it in the builder and save it again.");
                return false;
            }

            // Definitions saved before node ids were checked (or written straight to the
            // database) are refused here too; the Engine would refuse them anyway.
            if (Engine.QueryDefinitionValidator.ValidateNodes(nodes) is string nodesError)
            {
                failure = InvalidDefinition("This report's saved definition can't be run: " + nodesError);
                return false;
            }

            data = _dbManager.GetData(query.DatabaseConnection, definition!.ToJsonString(), selectedNodeId, start, length);
            if (data.DefinitionRejected)
            {
                failure = InvalidDefinition("This report's saved definition can't be run: " + data.ErrorText);
                return false;
            }
            if (data.Status != "ok")
            {
                failure = Upstream(data.ErrorText);
                return false;
            }

            return true;
        }
    }
}
