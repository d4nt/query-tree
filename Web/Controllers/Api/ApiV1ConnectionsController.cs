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
    /// </summary>
    public sealed class ApiV1ConnectionsController : ApiV1Controller
    {
        private readonly IPasswordManager _passwords;
        private readonly DbManager _dbManager;

        public ApiV1ConnectionsController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager)
            : base(dbContext, userManager)
        {
            _passwords = passwordManager;
            _dbManager = dbManager;
        }

        // --------------------------------------------------------------------- list

        [HttpGet("/api/v1/connections")]
        public IActionResult List()
        {
            string myId = Me.Id;
            int myOrg = Me.OrganisationId;

            // The organisation's own databases first, then those shared with the caller.
            var connections = Db.DatabaseConnections
                .Include(d => d.Organisation)
                .Include(d => d.Queries).ThenInclude(q => q.ScheduledReport)
                .Where(d => d.OrganisationId == myOrg ||
                            Db.UserDatabaseConnections.Any(uc => uc.DatabaseConnectionID == d.DatabaseConnectionID && uc.ApplicationUserID == myId))
                .ToList()
                .OrderBy(c => c.OrganisationId == myOrg ? 0 : 1)
                .ThenBy(c => c.Name);

            return Ok(connections.Select(c =>
            {
                var queries = c.Queries?.ToList() ?? new List<Query>();
                return new ConnectionSummaryDto(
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
                    c.OrganisationId == myOrg,
                    queries.Count,
                    queries.Count(q => q.ScheduledReport != null && q.ScheduledReport.FrequencyScheduled != FrequencyScheduled.None),
                    PermissionsFor(c));
            }).ToList());
        }

        // ------------------------------------------------------------------- detail

        [HttpGet("/api/v1/connections/{id:int}")]
        public IActionResult Detail(int id)
        {
            var connection = LoadConnection(id, DatabaseAccess.View);
            if (connection == null) return ResourceNotFound();

            return Ok(ToDto(connection));
        }

        // ------------------------------------------------------------------- create

        [HttpPost("/api/v1/connections")]
        public IActionResult Create([FromBody] ConnectionRequest request)
        {
            if (!TryValidate(request, existing: null, out var valid, out var invalid))
                return invalid;

            var connection = new DatabaseConnection
            {
                CreatedOn = DateTime.Now,
                OrganisationId = Me.OrganisationId
            };
            Apply(connection, request, valid);

            Db.DatabaseConnections.Add(connection);
            Db.SaveChanges();

            SaveSecrets(connection, request.Password, request.SshPassword);

            return CreatedAtAction(nameof(Detail), new { id = connection.DatabaseConnectionID },
                ToDto(LoadConnection(connection.DatabaseConnectionID, DatabaseAccess.View)!));
        }

        // -------------------------------------------------------------------- update

        [HttpPut("/api/v1/connections/{id:int}")]
        public IActionResult Update(int id, [FromBody] ConnectionRequest request)
        {
            var connection = LoadConnection(id, DatabaseAccess.Admin);
            if (connection == null) return ResourceNotFound();

            if (!TryValidate(request, connection, out var valid, out var invalid))
                return invalid;

            Apply(connection, request, valid);
            Db.SaveChanges();

            // A supplied password replaces the stored secret; an omitted one keeps it.
            SaveSecrets(connection, request.Password, request.SshPassword);

            return Ok(ToDto(LoadConnection(id, DatabaseAccess.View)!));
        }

        // --------------------------------------------------------------------- delete

        [HttpDelete("/api/v1/connections/{id:int}")]
        public IActionResult Delete(int id)
        {
            var connection = LoadConnection(id, DatabaseAccess.Admin);
            if (connection == null) return ResourceNotFound();

            _passwords.DeleteSecret(SecretKeys.DatabasePassword(id));
            _passwords.DeleteSecret(SecretKeys.SshPassword(id));

            Db.DatabaseConnections.Remove(connection);
            Db.UserDatabaseConnections.RemoveWhere(uc => uc.DatabaseConnectionID == id);
            Db.SaveChanges();

            return NoContent();
        }

        // ---------------------------------------------------------------------- test

        [HttpPost("/api/v1/connections/test")]
        public IActionResult Test([FromBody] ConnectionRequest request)
        {
            // Editing a saved connection: blank secrets mean "use the stored one".
            DatabaseConnection? existing = null;
            if (request.ConnectionId != null)
            {
                existing = LoadConnection(request.ConnectionId.Value, DatabaseAccess.Admin);
                if (existing == null) return ResourceNotFound();
            }

            if (!TryValidate(request, existing, out var valid, out var invalid, requireNames: false))
                return invalid;

            string? password = request.Password;
            if (password == null && existing != null)
                password = _passwords.GetSecret(SecretKeys.DatabasePassword(existing.DatabaseConnectionID));

            SshProxyCredentials? credentials = null;
            if (valid.UseSsh)
            {
                if (valid.SshKey != null)
                {
                    credentials = new SshProxyCredentials(_passwords, request.SshUsername, valid.SshKey);
                }
                else
                {
                    string? sshPassword = request.SshPassword;
                    if (sshPassword == null && existing != null)
                        sshPassword = _passwords.GetSecret(SecretKeys.SshPassword(existing.DatabaseConnectionID));
                    credentials = new SshProxyCredentials(_passwords, request.SshUsername, sshPassword);
                }
            }

            // Testing edits to a saved connection that still uses the same SSH server: its
            // trusted host key must match. A new connection, or a new SSH server, accepts any key
            // here; nothing is recorded until the connection is saved and used.
            string? trustedHostKey = existing != null && valid.UseSsh && SameSshServer(existing, request.SshServer, request.SshPort)
                ? existing.SshHostKeyFingerprint
                : null;

            bool ok = _dbManager.TryUseDbConnection(valid.Type, request.Server, request.Port, valid.UseSsh,
                request.SshServer, request.SshPort, credentials, trustedHostKey, request.Username, password, request.DatabaseName, out string? error);

            return Ok(new ConnectionTestResultDto(ok, ok ? null : error));
        }

        // -------------------------------------------------------------- ssh host key

        /// <summary>
        /// Forgets the SSH server's trusted host key, so the next connection trusts whatever key
        /// the server presents (trust on first use). For a server whose key really changed.
        /// </summary>
        [HttpDelete("/api/v1/connections/{id:int}/ssh-host-key")]
        public IActionResult ResetSshHostKey(int id)
        {
            var connection = LoadConnection(id, DatabaseAccess.Admin);
            if (connection == null) return ResourceNotFound();

            connection.SshHostKeyFingerprint = null;
            Db.SaveChanges();

            return Ok(ToDto(connection));
        }

        // --------------------------------------------------------------------- status

        [HttpGet("/api/v1/connections/{id:int}/status")]
        public IActionResult Status(int id)
        {
            var connection = LoadConnection(id, DatabaseAccess.View);
            if (connection == null) return ResourceNotFound();

            return Ok(new ConnectionStatusDto(_dbManager.CheckConnection(connection) ? "ok" : "error"));
        }

        // --------------------------------------------------------------------- tables

        [HttpGet("/api/v1/connections/{id:int}/tables")]
        public IActionResult Tables(int id)
        {
            var connection = LoadConnection(id, DatabaseAccess.View);
            if (connection == null) return ResourceNotFound();

            var model = _dbManager.GetDbModel(connection);
            if (model == null) return Upstream("Could not connect to the database to read its tables.");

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

        /// <summary>A validated connection request: the parsed type and the SSH settings to store.</summary>
        private sealed record ValidConnection(DatabaseType Type, bool UseSsh, SshKeyFile? SshKey);

        /// <summary>
        /// The rules shared by create, update and test: required fields, a known type, SSH
        /// tunnelling only for MySQL / PostgreSQL, and an SSH key the
        /// caller uploaded or the one already configured on <paramref name="existing"/>.
        /// </summary>
        private bool TryValidate(ConnectionRequest request, DatabaseConnection? existing,
            out ValidConnection valid, out IActionResult invalid, bool requireNames = true)
        {
            valid = null!;
            invalid = null!;

            if (string.IsNullOrWhiteSpace(request.Server) ||
                !ApiConventions.TryParseApiEnum(request.Type, out DatabaseType type) ||
                (requireNames && (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.DatabaseName))))
            {
                invalid = Validation(requireNames
                    ? "name, type, server and databaseName are required and type must be one of: mysql, sqlserver, postgresql."
                    : "server and a valid type are required.");
                return false;
            }

            bool useSsh = request.UseSsh && (type == DatabaseType.MySQL || type == DatabaseType.PostgreSQL);

            // Presence of sshKeyId means key-based SSH auth; otherwise sshPassword is used.
            SshKeyFile? key = null;
            if (useSsh && request.SshKeyId != null)
            {
                string myId = Me.Id;
                int? currentKeyId = existing?.SshKeyFileID;
                key = Db.SshKeyFiles.SingleOrDefault(k => k.Id == request.SshKeyId.Value && (k.CreatedBy.Id == myId || k.Id == currentKeyId));
                if (key == null)
                {
                    invalid = Validation("sshKeyId does not reference an SSH key file you uploaded.", "sshKeyId");
                    return false;
                }
            }

            valid = new ValidConnection(type, useSsh, key);
            return true;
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
            c.UseSsh ? c.SshHostKeyFingerprint : null,
            c.Organisation?.OrganisationName,
            c.OrganisationId == Me.OrganisationId,
            c.CreatedOn,
            PermissionsFor(c));

        private static bool SameSshServer(DatabaseConnection c, string? sshServer, int? sshPort) =>
            c.UseSsh
            && string.Equals(c.SshServer?.Trim(), sshServer?.Trim(), StringComparison.OrdinalIgnoreCase)
            && c.SshPort.GetValueOrDefault(22) == sshPort.GetValueOrDefault(22);

        private static void Apply(DatabaseConnection c, ConnectionRequest request, ValidConnection valid)
        {
            // The trusted host key belongs to one SSH server: pointing the connection at another
            // (or turning SSH off) forgets it, and the new server is trusted on first use.
            if (!valid.UseSsh || !SameSshServer(c, request.SshServer, request.SshPort))
                c.SshHostKeyFingerprint = null;

            c.Name = request.Name!.Trim();
            c.Type = valid.Type;
            c.Server = request.Server!.Trim();
            c.Port = request.Port;
            c.Username = request.Username;
            c.DatabaseName = request.DatabaseName!.Trim();
            c.Description = request.Description;

            c.UseSsh = valid.UseSsh;
            c.SshServer = valid.UseSsh ? request.SshServer : null;
            c.SshPort = valid.UseSsh ? request.SshPort : null;
            c.SshUsername = valid.UseSsh ? request.SshUsername : null;
            c.UseSshKey = valid.SshKey != null;
            c.SshKeyFileID = valid.SshKey?.Id;
        }

        private void SaveSecrets(DatabaseConnection c, string? password, string? sshPassword)
        {
            if (password != null)
                _passwords.SetSecret(SecretKeys.DatabasePassword(c.DatabaseConnectionID), password);

            if (c.UseSsh && !c.UseSshKey)
            {
                if (sshPassword != null)
                    _passwords.SetSecret(SecretKeys.SshPassword(c.DatabaseConnectionID), sshPassword);
            }
            else
            {
                // SSH off or key based: no stale SSH password may remain.
                _passwords.DeleteSecret(SecretKeys.SshPassword(c.DatabaseConnectionID));
            }
        }
    }
}
