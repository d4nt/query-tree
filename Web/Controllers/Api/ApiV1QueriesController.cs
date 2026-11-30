using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QueryTree.Managers;
using QueryTree.ViewModels;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Query CRUD plus result retrieval/export.
    /// A "query" is a saved node-graph definition (Engine JSON) bound to a database connection.
    /// </summary>
    public sealed class ApiV1QueriesController : ApiV1Controller
    {
        private static readonly ConvertManager ConvertManager = new();

        public ApiV1QueriesController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
        }

        // --------------------------------------------------------------------- list

        [HttpGet("/api/v1/connections/{id:int}/queries")]
        public IActionResult List(int id)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var connection = Db.DatabaseConnections
                .Include(d => d.Queries).ThenInclude(q => q.ScheduledReport)
                .Include(d => d.Queries).ThenInclude(q => q.CreatedBy)
                .Include(d => d.Queries).ThenInclude(q => q.LastEditedBy)
                .FirstOrDefault(d => d.DatabaseConnectionID == id);

            if (connection == null || UserCanViewDatabase(connection) == false)
                return ResourceNotFound();

            var queries = (connection.Queries ?? new List<Query>())
                .OrderByDescending(q => q.LastEditedOn)
                .Select(q => new QueryDto(
                    q.QueryID,
                    q.Name,
                    q.Description,
                    q.IsSimpleQuery,
                    q.DatabaseConnectionID,
                    q.QueryDefinition,
                    q.CreatedBy?.Email,
                    q.CreatedOn,
                    q.LastEditedBy?.Email,
                    q.LastEditedOn,
                    q.ScheduledReport != null && q.ScheduledReport.FrequencyScheduled != Enums.FrequencyScheduled.None))
                .ToList();

            return Ok(queries);
        }

        // ------------------------------------------------------------------- create

        [HttpPost("/api/v1/queries")]
        public IActionResult Create([FromBody] QueryCreateRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            if (string.IsNullOrWhiteSpace(request.Name))
                return Validation("name is required.", "name");

            var connection = Db.DatabaseConnections.FirstOrDefault(d => d.DatabaseConnectionID == request.ConnectionId);
            if (connection == null || UserCanModifyQuery(connection) == false)
                return ResourceNotFound();

            var query = new Query
            {
                DatabaseConnectionID = connection.DatabaseConnectionID,
                Name = request.Name,
                Description = request.Description,
                QueryDefinition = request.QueryDefinition,
                CreatedBy = user,
                LastEditedBy = user,
                CreatedOn = DateTime.Now,
                LastEditedOn = DateTime.Now,
                IsSimpleQuery = false
            };

            Db.Queries.Add(query);
            Db.SaveChanges();

            return CreatedAtAction(nameof(Detail), new { id = query.QueryID }, ToDto(query, connection));
        }

        // ------------------------------------------------------------------- detail

        [HttpGet("/api/v1/queries/{id:int}")]
        public IActionResult Detail(int id)
        {
            if (CurrentUser == null) return Unauthorized();

            var (query, connection) = FetchQuery(id);
            if (query == null || connection == null || UserCanViewDatabase(connection) == false)
                return ResourceNotFound();

            return Ok(ToDto(query, connection));
        }

        // ------------------------------------------------------------------- update

        [HttpPut("/api/v1/queries/{id:int}")]
        public IActionResult Update(int id, [FromBody] QueryUpdateRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var (query, connection) = FetchQuery(id);
            if (query == null || connection == null || UserCanModifyQuery(connection) == false)
                return ResourceNotFound();

            if (string.IsNullOrWhiteSpace(request.Name))
                return Validation("name is required.", "name");

            query.Name = request.Name;
            query.Description = request.Description;
            if (request.QueryDefinition != null)
            {
                query.QueryDefinition = request.QueryDefinition;
            }
            query.LastEditedBy = user;
            query.LastEditedOn = DateTime.Now;

            Db.Entry(query).State = EntityState.Modified;
            Db.SaveChanges();

            return Ok(ToDto(query, connection));
        }

        // -------------------------------------------------------------------- delete

        [HttpDelete("/api/v1/queries/{id:int}")]
        public IActionResult Delete(int id)
        {
            if (CurrentUser == null) return Unauthorized();

            var (query, connection) = FetchQuery(id);
            if (query == null || connection == null || UserCanModifyQuery(connection) == false)
                return ResourceNotFound();

            Db.Queries.Remove(query);
            Db.SaveChanges();

            return NoContent();
        }

        // -------------------------------------------------------------------- results

        [HttpGet("/api/v1/queries/{id:int}/results")]
        public IActionResult Results(int id, [FromQuery] int? start, [FromQuery] int? length)
        {
            if (CurrentUser == null) return Unauthorized();

            var (query, connection) = FetchQuery(id);
            if (query == null || connection == null || UserCanViewDatabase(connection) == false)
                return ResourceNotFound();

            var data = RunQuery(query, connection, start, length);
            if (data.Status != "ok")
            {
                return new ObjectResult(ApiConventions.Envelope(
                    ApiConventions.UpstreamError,
                    data.ErrorText ?? "The query could not be executed."))
                {
                    StatusCode = StatusCodes.Status502BadGateway
                };
            }

            return Ok(new QueryResultsDto(data.Status, data.Columns.ToList(), data.ColumnTypes.ToList(), data.Rows.ToList(), data.RowCount));
        }

        [HttpGet("/api/v1/queries/{id:int}/columns")]
        public IActionResult Columns(int id)
        {
            if (CurrentUser == null) return Unauthorized();

            var (query, connection) = FetchQuery(id);
            if (query == null || connection == null || UserCanViewDatabase(connection) == false)
                return ResourceNotFound();

            var data = RunQuery(query, connection, 0, 0);
            if (data.Status != "ok")
            {
                return new ObjectResult(ApiConventions.Envelope(
                    ApiConventions.UpstreamError,
                    data.ErrorText ?? "The query could not be executed."))
                {
                    StatusCode = StatusCodes.Status502BadGateway
                };
            }

            return Ok(data.Columns.ToList());
        }

        // --------------------------------------------------------------------- export

        [HttpGet("/api/v1/queries/{id:int}/export")]
        public IActionResult Export(int id)
        {
            if (CurrentUser == null) return Unauthorized();

            var (query, connection) = FetchQuery(id);
            if (query == null || connection == null || UserCanViewDatabase(connection) == false)
                return ResourceNotFound();

            var data = RunQuery(query, connection, null, null);
            if (data.Status != "ok")
            {
                return new ObjectResult(ApiConventions.Envelope(
                    ApiConventions.UpstreamError,
                    data.ErrorText ?? "The query could not be executed."))
                {
                    StatusCode = StatusCodes.Status502BadGateway
                };
            }

            var xlsx = ConvertManager.ToExcel(data);
            return File(xlsx, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "export.xlsx");
        }

        // --------------------------------------------------------------------- helpers

        private (Query?, DatabaseConnection?) FetchQuery(int id)
        {
            var query = Db.Queries
                .Include(q => q.CreatedBy)
                .Include(q => q.LastEditedBy)
                .Include(q => q.ScheduledReport)
                .Include(q => q.DatabaseConnection)
                    .ThenInclude(c => c.Organisation)
                .FirstOrDefault(q => q.QueryID == id);

            if (query == null) return (null, null);
            return (query, query.DatabaseConnection);
        }

        private QueryDto ToDto(Query q, DatabaseConnection c) => new(
            q.QueryID,
            q.Name,
            q.Description,
            q.IsSimpleQuery,
            q.DatabaseConnectionID,
            q.QueryDefinition,
            q.CreatedBy?.Email,
            q.CreatedOn,
            q.LastEditedBy?.Email,
            q.LastEditedOn,
            q.ScheduledReport != null && q.ScheduledReport.FrequencyScheduled != Enums.FrequencyScheduled.None);

        private QueryResponse RunQuery(Query query, DatabaseConnection connection, int? start, int? length)
        {
            if (string.IsNullOrWhiteSpace(query.QueryDefinition))
            {
                return new QueryResponse { Status = "error", ErrorText = "This query has no definition." };
            }

            var definition = JsonNode.Parse(query.QueryDefinition);
            var nodes = definition?["Nodes"]?.ToJsonString();
            var selectedNodeId = definition?["SelectedNodeId"]?.ToString();

            if (nodes == null || selectedNodeId == null)
            {
                return new QueryResponse { Status = "error", ErrorText = "The query definition is missing Nodes or SelectedNodeId." };
            }

            return DbMgr.GetData(connection, nodes, selectedNodeId, start, length);
        }
    }
}
