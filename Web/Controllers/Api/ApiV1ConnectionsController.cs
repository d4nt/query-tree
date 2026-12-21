using Microsoft.AspNetCore.Http;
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
    [Tags("Connections")]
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
        [ProducesResponseType<List<ConnectionSummaryDto>>(StatusCodes.Status200OK)]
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
        [ProducesResponseType<ConnectionDto>(StatusCodes.Status200OK)]
        public IActionResult Detail(int id)
        {
            var connection = LoadConnection(id, DatabaseAccess.View);
            if (connection == null) return ResourceNotFound();

            return Ok(ToDto(connection));
        }

        // ------------------------------------------------------------------- create

        [HttpPost("/api/v1/connections")]
        [ProducesResponseType<ConnectionDto>(StatusCodes.Status201Created)]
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

            SaveSecrets(connection, request, valid);

            return CreatedAtAction(nameof(Detail), new { id = connection.DatabaseConnectionID },
                ToDto(LoadConnection(connection.DatabaseConnectionID, DatabaseAccess.View)!));
        }

        // -------------------------------------------------------------------- update

        [HttpPut("/api/v1/connections/{id:int}")]
        [ProducesResponseType<ConnectionDto>(StatusCodes.Status200OK)]
        public IActionResult Update(int id, [FromBody] ConnectionRequest request)
        {
            var connection = LoadConnection(id, DatabaseAccess.Admin);
            if (connection == null) return ResourceNotFound();

            if (!TryValidate(request, connection, out var valid, out var invalid))
                return invalid;

            Apply(connection, request, valid);
            Db.SaveChanges();

            // A supplied password or private key replaces the stored secret; an omitted one keeps it.
            SaveSecrets(connection, request, valid);

            return Ok(ToDto(LoadConnection(id, DatabaseAccess.View)!));
        }

        // --------------------------------------------------------------------- delete

        [HttpDelete("/api/v1/connections/{id:int}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public IActionResult Delete(int id)
        {
            var connection = LoadConnection(id, DatabaseAccess.Admin);
            if (connection == null) return ResourceNotFound();

            _passwords.DeleteSecret(SecretKeys.DatabasePassword(id));
            _passwords.DeleteSecret(SecretKeys.SshPassword(id));
            SnowflakeKeyPair.Delete(_passwords, id);

            Db.DatabaseConnections.Remove(connection);
            Db.UserDatabaseConnections.RemoveWhere(uc => uc.DatabaseConnectionID == id);
            Db.SaveChanges();

            return NoContent();
        }

        // ---------------------------------------------------------------------- test

        [HttpPost("/api/v1/connections/test")]
        [ProducesResponseType<ConnectionTestResultDto>(StatusCodes.Status200OK)]
        [ApiErrors(StatusCodes.Status404NotFound)]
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

            // Snowflake key pair: the key sent with the request, else the saved connection's.
            var snowflake = valid.Snowflake;
            if (snowflake != null && valid.AuthMethod == DatabaseAuthMethod.KeyPair)
                snowflake = snowflake with { KeyPair = valid.NewKeyPair ?? SnowflakeKeyPair.Load(_passwords, existing!.DatabaseConnectionID) };

            string? password = null;
            if (valid.AuthMethod == DatabaseAuthMethod.Password)
            {
                password = request.Password;
                if (password == null && existing != null)
                    password = _passwords.GetSecret(SecretKeys.DatabasePassword(existing.DatabaseConnectionID));
            }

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

            // The key the user confirmed (sent with the request) must match. Otherwise, testing
            // edits to a saved connection that still uses the same SSH server: its trusted host
            // key must match. A new connection, or a new SSH server, accepts any key here and
            // reports it for the user to confirm; nothing is recorded by a test.
            string? trustedHostKey = !valid.UseSsh ? null
                : valid.ConfirmedHostKey
                  ?? (existing != null && SameSshServer(existing, request.SshServer, request.SshPort) ? existing.SshHostKeyFingerprint : null);

            // Snowflake names are used trimmed, as they would be saved.
            string? username = valid.Snowflake != null ? request.Username?.Trim() : request.Username;
            string? databaseName = valid.Snowflake != null ? request.DatabaseName?.Trim() : request.DatabaseName;

            var outcome = _dbManager.TestDbConnection(valid.Type, request.Server, request.Port, valid.UseSsh,
                request.SshServer, request.SshPort, credentials, trustedHostKey, username, password, databaseName, snowflake);

            string? presented = valid.UseSsh ? outcome.PresentedHostKeyFingerprint : null;
            var status = SshHostKeyTrust.Status(trustedHostKey, presented);
            return Ok(new ConnectionTestResultDto(
                outcome.Ok,
                outcome.Ok ? null : outcome.Error,
                status == null ? null : presented,
                status == null ? null : ApiConventions.ToApiString(status.Value)));
        }

        // -------------------------------------------------------------- ssh host key

        /// <summary>
        /// Forgets the SSH server's trusted host key, so the next connection trusts whatever key
        /// the server presents (trust on first use). For a server whose key really changed.
        /// </summary>
        [HttpDelete("/api/v1/connections/{id:int}/ssh-host-key")]
        [ProducesResponseType<ConnectionDto>(StatusCodes.Status200OK)]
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
        [ProducesResponseType<ConnectionStatusDto>(StatusCodes.Status200OK)]
        public IActionResult Status(int id)
        {
            var connection = LoadConnection(id, DatabaseAccess.View);
            if (connection == null) return ResourceNotFound();

            return Ok(new ConnectionStatusDto(_dbManager.CheckConnection(connection) ? "ok" : "error"));
        }

        // --------------------------------------------------------------------- tables

        [HttpGet("/api/v1/connections/{id:int}/tables")]
        [ProducesResponseType<List<TableDto>>(StatusCodes.Status200OK)]
        [ApiErrors(StatusCodes.Status502BadGateway)]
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

        /// <summary>
        /// A validated connection request: the parsed type, the SSH settings to store and, for
        /// Snowflake, its account settings (trimmed), how it signs in and, when the request sent
        /// one, the checked private key (null: keep the stored key).
        /// </summary>
        private sealed record ValidConnection(DatabaseType Type, bool UseSsh, SshKeyFile? SshKey, SnowflakeSettings? Snowflake = null,
            DatabaseAuthMethod AuthMethod = DatabaseAuthMethod.Password, SnowflakeKeyPair? NewKeyPair = null, string? ConfirmedHostKey = null);

        /// <summary>Snowflake connects to <c>&lt;account&gt;.snowflakecomputing.com</c> over HTTPS.</summary>
        private const string SnowflakeHostSuffix = ".snowflakecomputing.com";
        private const int SnowflakePort = 443;
        private const int MaxSnowflakeNameLength = 255;

        /// <summary>
        /// An account identifier (<c>orgname-accountname</c>, or a locator such as
        /// <c>xy12345.us-east-2.aws</c>): it becomes part of a host name, so only letters, digits,
        /// <c>-</c>, <c>_</c> and <c>.</c>.
        /// </summary>
        private static readonly System.Text.RegularExpressions.Regex SnowflakeAccountPattern =
            new(@"^[A-Za-z0-9][A-Za-z0-9._-]*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>
        /// The rules shared by create, update and test: required fields, a known type, SSH
        /// tunnelling only for MySQL / PostgreSQL (refused outright for Snowflake), an SSH key the
        /// caller uploaded or the one already configured on <paramref name="existing"/>, and the
        /// Snowflake fields (<see cref="TryValidateSnowflake"/>).
        /// </summary>
        private bool TryValidate(ConnectionRequest request, DatabaseConnection? existing,
            out ValidConnection valid, out IActionResult invalid, bool requireNames = true)
        {
            valid = null!;
            invalid = null!;

            bool knownType = ApiConventions.TryParseApiEnum(request.Type, out DatabaseType type);
            if (knownType && type == DatabaseType.Snowflake)
                return TryValidateSnowflake(request, existing, requireNames, out valid, out invalid);

            // Key pair authentication is Snowflake's; the other types sign in with a password.
            if (request.AuthMethod != null &&
                (!ApiConventions.TryParseApiEnum(request.AuthMethod, out DatabaseAuthMethod method) || method != DatabaseAuthMethod.Password))
            {
                invalid = Validation("authMethod must be password: key pair authentication is only for Snowflake.", "authMethod");
                return false;
            }

            if (string.IsNullOrWhiteSpace(request.Server) || !knownType ||
                (requireNames && (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.DatabaseName))))
            {
                invalid = Validation(requireNames
                    ? "name, type, server and databaseName are required and type must be one of: mysql, sqlserver, postgresql, snowflake."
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

            // A host key fingerprint the user confirmed (only meaningful with an SSH tunnel).
            string? confirmedHostKey = null;
            if (useSsh && !string.IsNullOrWhiteSpace(request.SshHostKeyFingerprint))
            {
                confirmedHostKey = request.SshHostKeyFingerprint.Trim();
                if (!SshHostKeyTrust.IsFingerprint(confirmedHostKey))
                {
                    invalid = Validation("sshHostKeyFingerprint must be an SSH host key fingerprint such as SHA256:<43 base64 characters>.", "sshHostKeyFingerprint");
                    return false;
                }
            }

            valid = new ValidConnection(type, useSsh, key, ConfirmedHostKey: confirmedHostKey);
            return true;
        }

        /// <summary>
        /// Snowflake: no server/port (the account identifier names the endpoint) and no SSH tunnel
        /// (refused, not silently dropped). account and username are always required; name,
        /// databaseName, warehouse and schema too when saving; role is optional. The names go into
        /// the driver's connection string, whose parser doesn't honour quoting for every keyword
        /// (a quoted database, schema, warehouse or role name is cut at its first ';'), so they may
        /// not contain quotes, ';' or control characters.
        /// <para>
        /// authMethod is <c>password</c> or <c>keypair</c> (omitted: the saved connection's
        /// method, else password). Key pair needs a privateKey (an RSA private key in PEM form,
        /// with privateKeyPassphrase when it is encrypted) unless the saved connection already
        /// has one; going back to a password from a key pair needs the password.
        /// </para>
        /// </summary>
        private bool TryValidateSnowflake(ConnectionRequest request, DatabaseConnection? existing, bool requireNames,
            out ValidConnection valid, out IActionResult invalid)
        {
            valid = null!;
            invalid = null!;
            var errors = new Dictionary<string, string[]>();
            void Fail(string field, string message) => errors[field] = new[] { message };

            if (request.UseSsh)
                Fail("useSsh", "SSH tunnels aren't supported for Snowflake.");

            string? account = request.Account?.Trim();
            if (string.IsNullOrEmpty(account))
                Fail("account", "account is required for Snowflake.");
            else if (account.EndsWith(SnowflakeHostSuffix, StringComparison.OrdinalIgnoreCase))
                Fail("account", "account is the account identifier (e.g. myorg-myaccount), not the host name.");
            else if (account.Length > MaxSnowflakeNameLength || !SnowflakeAccountPattern.IsMatch(account))
                Fail("account", "account may only contain letters, digits, '-', '_' and '.'.");

            if (requireNames && string.IsNullOrWhiteSpace(request.Name))
                Fail("name", "name is required.");

            CheckName("username", request.Username, required: true);
            CheckName("databaseName", request.DatabaseName, requireNames);
            CheckName("warehouse", request.Warehouse, requireNames);
            CheckName("schema", request.Schema, requireNames);
            CheckName("role", request.Role, required: false);

            // The saved connection's sign-in, if it is a Snowflake one.
            DatabaseAuthMethod? existingMethod = existing?.Type == DatabaseType.Snowflake ? existing.AuthMethod : null;
            DatabaseAuthMethod authMethod = existingMethod ?? DatabaseAuthMethod.Password;
            SnowflakeKeyPair? newKeyPair = null;
            if (request.AuthMethod != null && !ApiConventions.TryParseApiEnum(request.AuthMethod, out authMethod))
            {
                Fail("authMethod", "authMethod must be one of: password, keypair.");
            }
            else if (authMethod == DatabaseAuthMethod.KeyPair)
            {
                if (!string.IsNullOrWhiteSpace(request.PrivateKey))
                {
                    if (!SnowflakeKeyPair.TryParse(request.PrivateKey, request.PrivateKeyPassphrase, out newKeyPair, out string field, out string message))
                        Fail(field, message);
                }
                else if (existingMethod != DatabaseAuthMethod.KeyPair)
                {
                    Fail("privateKey", "privateKey is required for key pair authentication.");
                }
            }
            else if (existingMethod == DatabaseAuthMethod.KeyPair && request.Password == null)
            {
                Fail("password", "password is required to switch from key pair authentication to a password.");
            }

            if (errors.Count > 0)
            {
                invalid = ValidationDetails(string.Join(" ", errors.Values.Select(v => v[0])), errors);
                return false;
            }

            valid = new ValidConnection(DatabaseType.Snowflake, UseSsh: false, SshKey: null,
                new SnowflakeSettings(account!, Blank(request.Warehouse), Blank(request.Schema), Blank(request.Role)),
                authMethod, newKeyPair);
            return true;

            void CheckName(string field, string? value, bool required)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    if (required) Fail(field, $"{field} is required for Snowflake.");
                }
                else if (value.Trim().Length > MaxSnowflakeNameLength)
                    Fail(field, $"{field} may be at most {MaxSnowflakeNameLength} characters.");
                else if (value.Any(c => c == '"' || c == '\'' || c == ';' || char.IsControl(c)))
                    Fail(field, $"{field} may not contain quotes, ';' or control characters.");
            }

            static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private ConnectionDto ToDto(DatabaseConnection c) => new(
            c.DatabaseConnectionID,
            c.Name,
            ApiConventions.ToApiString(c.Type),
            c.Server,
            c.Port,
            c.Username,
            c.DatabaseName,
            c.Type == DatabaseType.Snowflake ? c.Account : null,
            c.Type == DatabaseType.Snowflake ? c.Warehouse : null,
            c.Type == DatabaseType.Snowflake ? c.SchemaName : null,
            c.Type == DatabaseType.Snowflake ? c.Role : null,
            ApiConventions.ToApiString(c.AuthMethod),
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
            // A fingerprint the user confirmed (after "Test connection") is the only key trusted
            // from now on, replacing any other.
            if (valid.ConfirmedHostKey != null)
                c.SshHostKeyFingerprint = valid.ConfirmedHostKey;

            c.Name = request.Name!.Trim();
            c.Type = valid.Type;
            c.DatabaseName = request.DatabaseName!.Trim();
            c.Description = request.Description;

            if (valid.Snowflake is { } snowflake)
            {
                // No host/port of its own: Server/Port show the endpoint the account names.
                c.Server = snowflake.Account + SnowflakeHostSuffix;
                c.Port = SnowflakePort;
                c.Username = request.Username!.Trim();
                c.Account = snowflake.Account;
                c.Warehouse = snowflake.Warehouse;
                c.SchemaName = snowflake.Schema;
                c.Role = snowflake.Role;
            }
            else
            {
                c.Server = request.Server!.Trim();
                c.Port = request.Port;
                c.Username = request.Username;
                c.Account = null;
                c.Warehouse = null;
                c.SchemaName = null;
                c.Role = null;
            }

            c.AuthMethod = valid.AuthMethod;
            c.UseSsh = valid.UseSsh;
            c.SshServer = valid.UseSsh ? request.SshServer : null;
            c.SshPort = valid.UseSsh ? request.SshPort : null;
            c.SshUsername = valid.UseSsh ? request.SshUsername : null;
            c.UseSshKey = valid.SshKey != null;
            c.SshKeyFileID = valid.SshKey?.Id;
        }

        /// <summary>
        /// Stores the secrets the saved connection signs in with and removes the ones it no longer
        /// uses: a key pair connection keeps no database password, a password one no private key,
        /// and a connection without (password-based) SSH no SSH password.
        /// </summary>
        private void SaveSecrets(DatabaseConnection c, ConnectionRequest request, ValidConnection valid)
        {
            int id = c.DatabaseConnectionID;
            if (c.AuthMethod == DatabaseAuthMethod.KeyPair)
            {
                _passwords.DeleteSecret(SecretKeys.DatabasePassword(id));
                // A new key replaces the stored key and passphrase together; none sent keeps both.
                valid.NewKeyPair?.Save(_passwords, id);
            }
            else
            {
                if (request.Password != null)
                    _passwords.SetSecret(SecretKeys.DatabasePassword(id), request.Password);
                SnowflakeKeyPair.Delete(_passwords, id);
            }

            if (c.UseSsh && !c.UseSshKey)
            {
                if (request.SshPassword != null)
                    _passwords.SetSecret(SecretKeys.SshPassword(id), request.SshPassword);
            }
            else
            {
                // SSH off or key based: no stale SSH password may remain.
                _passwords.DeleteSecret(SecretKeys.SshPassword(id));
            }
        }
    }
}
