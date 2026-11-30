using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QueryTree.Enums;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// CRUD + introspection for database connections.
    /// Wraps the same managers/rules as the legacy MVC controllers (HomeController /
    /// ApiController); the legacy UI keeps using its own endpoints until it is replaced.
    /// </summary>
    public sealed class ApiV1ConnectionsController : ApiV1Controller
    {
        public ApiV1ConnectionsController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
        }

        // --------------------------------------------------------------------- list

        [HttpGet("/api/v1/connections")]
        public IActionResult List()
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var orgConns = Db.DatabaseConnections
                .Where(d => d.OrganisationId == user.OrganisationId)
                .Include(d => d.Organisation)
                .Include(d => d.Queries)
                .ThenInclude(q => q.ScheduledReport)
                .ToList();

            var sharedConns = Db.DatabaseConnections
                .Include(d => d.Organisation)
                .Include(d => d.Queries)
                .Where(d => Db.UserDatabaseConnections.Any(uc => uc.DatabaseConnectionID == d.DatabaseConnectionID && uc.ApplicationUserID == user.Id))
                .ToList();

            var result = new List<ConnectionSummaryDto>();

            void Add(DatabaseConnection c, int? sharedType = null)
            {
                if (result.Any(r => r.Id == c.DatabaseConnectionID)) return;

                var queries = c.Queries?.ToList() ?? new List<Query>();
                result.Add(new ConnectionSummaryDto(
                    c.DatabaseConnectionID,
                    c.Name,
                    ApiConventions.ToApiString(c.Type),
                    c.Server,
                    c.Port,
                    c.Username,
                    c.DatabaseName,
                    c.Description,
                    c.UseSsh,
                    c.Organisation?.OrganisationName,
                    c.OrganisationId == CurrentUser?.OrganisationId,
                    queries.Count,
                    queries.Count(q => q.ScheduledReport != null && q.ScheduledReport.FrequencyScheduled != FrequencyScheduled.None),
                    PermissionsFor(c)));
            }

            foreach (var c in orgConns.OrderBy(c => c.Name)) Add(c);
            foreach (var c in sharedConns.OrderBy(c => c.Name)) Add(c);

            return Ok(result);
        }

        // ------------------------------------------------------------------- detail

        [HttpGet("/api/v1/connections/{id:int}")]
        public IActionResult Detail(int id)
        {
            var connection = Db.DatabaseConnections
                .Include(d => d.Organisation)
                .Include(d => d.SshKeyFile)
                .FirstOrDefault(d => d.DatabaseConnectionID == id);

            if (connection == null || UserCanViewDatabase(connection) == false)
                return ResourceNotFound();

            return Ok(ToDto(connection));
        }

        // ------------------------------------------------------------------- create

        [HttpPost("/api/v1/connections")]
        public IActionResult Create([FromBody] ConnectionCreateRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            if (string.IsNullOrWhiteSpace(request.Name) ||
                string.IsNullOrWhiteSpace(request.Server) ||
                string.IsNullOrWhiteSpace(request.DatabaseName) ||
                !ApiConventions.TryParseApiEnum(request.Type, out DatabaseType type))
            {
                return Validation("name, type, server and databaseName are required and type must be one of: mysql, sqlserver, postgresql.");
            }

            // SSH tunneling is only supported for MySQL / PostgreSQL (same rule as the legacy UI).
            bool useSsh = request.UseSsh && (type == DatabaseType.MySQL || type == DatabaseType.PostgreSQL);

            // Presence of sshKeyId means key-based SSH auth; otherwise sshPassword is used.
            int? sshKeyId = null;
            if (useSsh && request.SshKeyId != null)
            {
                if (Db.SshKeyFiles.SingleOrDefault(k => k.Id == request.SshKeyId.Value && k.CreatedBy.Id == user.Id) == null)
                {
                    return Validation("sshKeyId does not reference an SSH key file you uploaded.", "sshKeyId");
                }
                sshKeyId = request.SshKeyId.Value;
            }

            var connection = new DatabaseConnection
            {
                CreatedOn = DateTime.Now,
                OrganisationId = user.OrganisationId
            };

            ApplyFields(connection, request.Name, type, request.Server, request.Port, request.Username, request.DatabaseName, request.Description, useSsh, request.SshServer, request.SshPort, request.SshUsername, sshKeyId);

            Db.DatabaseConnections.Add(connection);
            Db.SaveChanges();

            SaveSecrets(connection, request.Password, useSsh && sshKeyId == null ? request.SshPassword : null);

            return CreatedAtAction(nameof(Detail), new { id = connection.DatabaseConnectionID }, ToDto(Fetch(connection.DatabaseConnectionID)));
        }

        // -------------------------------------------------------------------- update

        [HttpPut("/api/v1/connections/{id:int}")]
        public IActionResult Update(int id, [FromBody] ConnectionUpdateRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var connection = Db.DatabaseConnections
                .Include(d => d.SshKeyFile)
                .FirstOrDefault(d => d.DatabaseConnectionID == id);

            if (connection == null || UserCanModifyDatabase(connection) == false)
                return ResourceNotFound();

            if (string.IsNullOrWhiteSpace(request.Name) ||
                string.IsNullOrWhiteSpace(request.Server) ||
                string.IsNullOrWhiteSpace(request.DatabaseName) ||
                !ApiConventions.TryParseApiEnum(request.Type, out DatabaseType type))
            {
                return Validation("name, type, server and databaseName are required and type must be one of: mysql, sqlserver, postgresql.");
            }

            bool useSsh = request.UseSsh && (type == DatabaseType.MySQL || type == DatabaseType.PostgreSQL);

            int? sshKeyId = null;
            if (useSsh && request.SshKeyId != null)
            {
                // Your own key, or keep the key another admin already configured here.
                int? currentKeyId = connection.SshKeyFileID;
                if (Db.SshKeyFiles.SingleOrDefault(k => k.Id == request.SshKeyId.Value && (k.CreatedBy.Id == user.Id || k.Id == currentKeyId)) == null)
                {
                    return Validation("sshKeyId does not reference an SSH key file you uploaded.", "sshKeyId");
                }
                sshKeyId = request.SshKeyId.Value;
            }

            ApplyFields(connection, request.Name, type, request.Server, request.Port, request.Username, request.DatabaseName, request.Description, useSsh, request.SshServer, request.SshPort, request.SshUsername, sshKeyId);

            Db.Entry(connection).State = EntityState.Modified;
            Db.SaveChanges();

            // When a new password was supplied it replaces the stored secret; otherwise the
            // existing secret is kept. (The legacy UI behaves the same via its view model.)
            SaveSecrets(connection, request.Password, useSsh && sshKeyId == null ? request.SshPassword : null);

            return Ok(ToDto(Fetch(connection.DatabaseConnectionID)));
        }

        // --------------------------------------------------------------------- delete

        [HttpDelete("/api/v1/connections/{id:int}")]
        public IActionResult Delete(int id)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var connection = Db.DatabaseConnections.Find(id);
            if (connection == null || UserCanDeleteDatabase(connection) == false)
                return ResourceNotFound();

            DeleteSecrets(connection);

            Db.DatabaseConnections.Remove(connection);
            Db.UserDatabaseConnections.RemoveWhere(uc => uc.DatabaseConnectionID == id);
            Db.SaveChanges();

            return NoContent();
        }

        // ---------------------------------------------------------------------- test

        [HttpPost("/api/v1/connections/test")]
        public IActionResult Test([FromBody] ConnectionTestRequest request)
        {
            if (CurrentUser == null) return Unauthorized();
            if (string.IsNullOrWhiteSpace(request.Server) || !ApiConventions.TryParseApiEnum(request.Type, out DatabaseType type))
                return Validation("server and a valid type are required.");

            // Editing a saved connection: blank secrets mean "keep the stored one".
            DatabaseConnection? existing = null;
            if (request.ConnectionId != null)
            {
                existing = Fetch(request.ConnectionId.Value);
                if (existing == null || UserCanModifyDatabase(existing) == false)
                    return ResourceNotFound();
            }

            string? password = request.Password;
            if (password == null && existing != null)
                password = Passwords.GetSecret(SecretType.DatabasePassword.ToString() + "_" + existing.DatabaseConnectionID);

            SshProxyCredentials? credentials = null;
            if (request.UseSsh)
            {
                if (request.SshKeyId != null)
                {
                    // Only the caller's own keys, or the key already configured on the connection being edited.
                    var userId = CurrentUser.Id;
                    var key = Db.SshKeyFiles.SingleOrDefault(k => k.Id == request.SshKeyId.Value &&
                        (k.CreatedBy.Id == userId || (existing != null && existing.SshKeyFileID == k.Id)));
                    if (key == null)
                        return Validation("sshKeyId does not reference an SSH key file you uploaded.", "sshKeyId");
                    credentials = new SshProxyCredentials(Passwords, request.SshUsername, key);
                }
                else
                {
                    string? sshPassword = request.SshPassword;
                    if (sshPassword == null && existing != null)
                        sshPassword = Passwords.GetSecret(SecretType.SSHPassword.ToString() + "_" + existing.DatabaseConnectionID);
                    credentials = new SshProxyCredentials(Passwords, request.SshUsername, sshPassword);
                }
            }

            string? error;
            bool ok = DbMgr.TryUseDbConnection(type, request.Server, request.Port, request.UseSsh, request.SshServer, request.SshPort, credentials, request.Username, password, request.DatabaseName, out error);

            return Ok(new ConnectionTestResultDto(ok, ok ? null : error));
        }

        // --------------------------------------------------------------------- status

        [HttpGet("/api/v1/connections/{id:int}/status")]
        public IActionResult Status(int id)
        {
            var connection = Fetch(id);
            if (connection == null || UserCanViewDatabase(connection) == false)
                return ResourceNotFound();

            return Ok(new ConnectionStatusDto(DbMgr.CheckConnection(connection) ? "ok" : "error"));
        }

        // --------------------------------------------------------------------- tables

        [HttpGet("/api/v1/connections/{id:int}/tables")]
        public IActionResult Tables(int id)
        {
            var connection = Fetch(id);
            if (connection == null || UserCanViewDatabase(connection) == false)
                return ResourceNotFound();

            var model = DbMgr.GetDbModel(connection);
            if (model == null)
                return ResourceNotFound();

            var tables = model.Tables
                .OrderBy(t => t.DisplayName)
                .Select(t => new TableDto(
                    t.Name,
                    t.DisplayName,
                    // Keep the database model's column order (no re-sorting here): the engine
                    // addresses columns by index, so clients building node graphs must see
                    // exactly the order it uses.
                    (t.Columns ?? new List<DbColumn>())
                        .Select(c => new TableColumnDto(
                            c.Name,
                            c.DataType,
                            c.IsPrimaryKey,
                            c.Parent?.Table?.DisplayName,
                            c.Parent?.Name))
                        .ToList()))
                .ToList();

            return Ok(tables);
        }

        // --------------------------------------------------------------------- helpers

        private DatabaseConnection? Fetch(int id)
        {
            return Db.DatabaseConnections
                .Include(d => d.Organisation)
                .Include(d => d.SshKeyFile)
                .FirstOrDefault(d => d.DatabaseConnectionID == id);
        }

        private ConnectionDto ToDto(DatabaseConnection c) => new(
            c.DatabaseConnectionID,
            c.Name,
            ApiConventions.ToApiString(c.Type),
            c.Server,
            c.Port,
            c.Username,
            c.DatabaseName,
            c.Description,
            c.UseSsh,
            c.UseSshKey,
            c.UseSsh ? c.SshServer : null,
            c.UseSsh ? c.SshPort : null,
            c.UseSsh ? c.SshUsername : null,
            c.UseSsh && c.UseSshKey ? c.SshKeyFileID : null,
            c.Organisation?.OrganisationName,
            c.OrganisationId == CurrentUser?.OrganisationId,
            c.CreatedOn,
            PermissionsFor(c));

        private static void ApplyFields(
            DatabaseConnection c, string name, DatabaseType type, string server, int port,
            string username, string databaseName, string? description,
            bool useSsh, string? sshServer, int? sshPort, string? sshUsername, int? sshKeyId)
        {
            c.Name = name;
            c.Type = type;
            c.Server = server;
            c.Port = port;
            c.Username = username;
            c.DatabaseName = databaseName;
            c.Description = description;

            c.UseSsh = useSsh;
            if (useSsh)
            {
                c.SshServer = sshServer;
                c.SshPort = sshPort;
                c.SshUsername = sshUsername;
                c.UseSshKey = sshKeyId != null;
                c.SshKeyFileID = sshKeyId;
            }
            else
            {
                c.SshServer = null;
                c.SshPort = null;
                c.SshUsername = null;
                c.UseSshKey = false;
                c.SshKeyFileID = null;
            }
        }

        private void SaveSecrets(DatabaseConnection c, string? password, string? sshPassword)
        {
            if (password != null)
            {
                Passwords.SetSecret(SecretType.DatabasePassword.ToString() + "_" + c.DatabaseConnectionID, password);
            }

            if (c.UseSsh && !c.UseSshKey)
            {
                if (sshPassword != null)
                {
                    Passwords.SetSecret(SecretType.SSHPassword.ToString() + "_" + c.DatabaseConnectionID, sshPassword);
                }
            }
            else
            {
                // SSH disabled or key based: make sure no stale SSH password remains.
                Passwords.DeleteSecret(SecretType.SSHPassword.ToString() + "_" + c.DatabaseConnectionID);
            }
        }

        private void DeleteSecrets(DatabaseConnection c)
        {
            Passwords.DeleteSecret(SecretType.DatabasePassword.ToString() + "_" + c.DatabaseConnectionID);
            if (c.UseSsh && !c.UseSshKey)
            {
                Passwords.DeleteSecret(SecretType.SSHPassword.ToString() + "_" + c.DatabaseConnectionID);
            }
        }
    }
}
