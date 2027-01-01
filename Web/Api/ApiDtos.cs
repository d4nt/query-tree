using System;
using System.Collections.Generic;
using System.Linq;
using QueryTree.Models;

namespace QueryTree.Api
{
    // ------------------------------------------------------------------ session

    public sealed record SessionUserDto(string Id, string FirstName, string LastName, string Email);
    public sealed record OrganisationDto(int Id, string Name);
    public sealed record SessionDto(SessionUserDto User, OrganisationDto Organisation);

    /// <summary>The anti-forgery token to send back in the X-XSRF-TOKEN header on mutations.</summary>
    public sealed record AntiforgeryTokenDto(string Token);

    /// <summary>Branding and feature flags (anonymous, so the login page can use them).</summary>
    public sealed record SettingsDto(
        string SystemName,
        string? SystemLogo,
        string? ExtraCss,
        bool AllowAdvancedQuery,
        string? PrivacyLinkUrl,
        string? PrivacyLinkText);

    /// <summary>Whether an invitation email went out (false when the mail server failed: the change is still saved).</summary>
    public sealed record EmailSentDto(bool EmailSent);

    // ------------------------------------------------------------------ connections

    public sealed record ConnectionPermissionsDto(
        bool CanModifyQuery,
        bool CanModifyDatabase,
        bool CanManageAccess,
        bool CanDeleteDatabase);

    public sealed record ConnectionSummaryDto(
        int Id,
        string Name,
        [property: ApiEnum(typeof(Enums.DatabaseType))] string Type,
        string Server,
        int Port,
        string Username,
        string DatabaseName,
        string? Description,
        bool UseSsh,
        string? OrganisationName,
        bool OwnedByMyOrganisation,
        int QueryCount,
        int ScheduledReportCount,
        ConnectionPermissionsDto Permissions);

    public sealed record ConnectionDto(
        int Id,
        string Name,
        [property: ApiEnum(typeof(Enums.DatabaseType))] string Type,
        string Server,
        int Port,
        string Username,
        string DatabaseName,
        string? Account,
        string? Warehouse,
        string? Schema,
        string? Role,
        [property: ApiEnum(typeof(Enums.DatabaseAuthMethod))] string AuthMethod,
        string? Description,
        bool UseSsh,
        bool UseSshKey,
        string? SshServer,
        int? SshPort,
        string? SshUsername,
        int? SshKeyId,
        string? SshHostKeyFingerprint,
        string? OrganisationName,
        bool OwnedByMyOrganisation,
        DateTime CreatedOn,
        ConnectionPermissionsDto Permissions);

    /// <summary>
    /// Body of POST /connections (create), PUT /connections/{id} (update) and
    /// POST /connections/test. Passwords are optional on update and test: omitted means
    /// "keep / use the stored secret". <see cref="ConnectionId"/> is for testing edits to a
    /// saved connection (its stored secrets and SSH key may then be used); <see cref="Name"/>
    /// isn't needed to test. <see cref="Account"/>, <see cref="Warehouse"/>, <see cref="Schema"/>
    /// and <see cref="Role"/> are for Snowflake (which has no server/port and no SSH tunnel), as
    /// are <see cref="AuthMethod"/> <c>keypair</c>, <see cref="PrivateKey"/> (the text of an RSA
    /// private key PEM file) and <see cref="PrivateKeyPassphrase"/> (for an encrypted key). Like
    /// passwords, the key and passphrase are write-only: omitted on update or test means "keep /
    /// use the stored key"; a new key replaces the stored key and passphrase together.
    /// <see cref="SshHostKeyFingerprint"/> is an SSH host key fingerprint the user confirmed
    /// (<c>SHA256:</c> + 43 base64 characters, as "Test connection" returns it): on create and
    /// update it becomes the connection's trusted host key (replacing any other), and a test
    /// accepts only that key. Omitted keeps the trusted key (forgotten when the SSH server changes).
    /// </summary>
    public sealed record ConnectionRequest(
        string? Name,
        [property: ApiEnum(typeof(Enums.DatabaseType))] string? Type,
        string? Server,
        int Port,
        string? Username,
        string? DatabaseName,
        string? Description,
        string? Password,
        bool UseSsh,
        string? SshServer,
        int? SshPort,
        string? SshUsername,
        string? SshPassword,
        int? SshKeyId,
        int? ConnectionId = null,
        string? Account = null,
        string? Warehouse = null,
        string? Schema = null,
        string? Role = null,
        [property: ApiEnum(typeof(Enums.DatabaseAuthMethod))] string? AuthMethod = null,
        string? PrivateKey = null,
        string? PrivateKeyPassphrase = null,
        string? SshHostKeyFingerprint = null);

    /// <summary>
    /// The result of POST /connections/test. Over SSH, once the key exchange got that far,
    /// <see cref="SshHostKeyFingerprint"/> is the host key the SSH server presented (accepted or
    /// not) and <see cref="SshHostKeyStatus"/> how it relates to the trusted one: <c>new</c>
    /// (nothing trusted: confirm it), <c>trusted</c> (it matches) or <c>changed</c> (a different
    /// key: the tunnel was refused). Both null otherwise.
    /// </summary>
    public sealed record ConnectionTestResultDto(
        bool Ok,
        string? Error,
        string? SshHostKeyFingerprint = null,
        [property: ApiEnum(typeof(Enums.SshHostKeyStatus))] string? SshHostKeyStatus = null);
    public sealed record ConnectionStatusDto(string Status);

    /// <summary>
    /// A table column. <see cref="ReferencesTable"/>/<see cref="ReferencesColumn"/> are set when the
    /// column is a foreign key (the parent table's display name and key column).
    /// </summary>
    public sealed record TableColumnDto(
        string Name,
        string DataType,
        bool IsPrimaryKey,
        string? ReferencesTable = null,
        string? ReferencesColumn = null);
    public sealed record TableDto(string Name, string DisplayName, List<TableColumnDto> Columns);

    /// <summary>An SSH private key file the current user uploaded (the key itself is never returned).</summary>
    public sealed record SshKeyDto(int Id, string Filename, DateTime CreatedOn);
    public sealed record SshKeyCreatedDto(int Id, string Filename);

    // ------------------------------------------------------------------ queries

    public sealed record QueryDto(
        int Id,
        string Name,
        string? Description,
        int ConnectionId,
        string? QueryDefinition,
        string? CreatedByEmail,
        DateTime? CreatedOn,
        string? LastEditedByEmail,
        DateTime? LastEditedOn,
        bool HasSchedule)
    {
        /// <summary>Maps a saved query (with its authors and schedule loaded).</summary>
        public static QueryDto From(Query q) => new(
            q.QueryID,
            q.Name,
            q.Description,
            q.DatabaseConnectionID,
            // Served at the current SchemaVersion (stored reports are upgraded on read, never in
            // bulk), so the SPA only needs to understand the latest shape. Unreadable text as is.
            Engine.QuerySchema.TryUpgradeToJson(q.QueryDefinition) ?? q.QueryDefinition,
            q.CreatedBy?.Email,
            q.CreatedOn,
            q.LastEditedBy?.Email,
            q.LastEditedOn,
            q.ScheduledReport != null && q.ScheduledReport.FrequencyScheduled != Enums.FrequencyScheduled.None);
    }

    public sealed record QueryCreateRequest(
        int ConnectionId,
        string Name,
        string? Description,
        string? QueryDefinition);

    public sealed record QueryUpdateRequest(
        string Name,
        string? Description,
        string? QueryDefinition);

    // ------------------------------------------------------------------ results

    public sealed record QueryResultsDto(
        string Status,
        List<string> Columns,
        List<string> ColumnTypes,
        List<IList<object>> Rows,
        long RowCount)
    {
        public static QueryResultsDto From(Models.QueryResponse data) =>
            new(data.Status, data.Columns.ToList(), data.ColumnTypes.ToList(), data.Rows.ToList(), data.RowCount);
    }

    // ------------------------------------------------------------------ schedule

    /// <summary>
    /// A report's email schedule. <see cref="NextRun"/>, <see cref="LastRun"/> and
    /// <see cref="LastRunStatus"/> (e.g. "Succeeded", "Failed") come from the Hangfire job
    /// and are null until known.
    /// </summary>
    public sealed record ScheduleDto(
        [property: ApiEnum(typeof(Enums.FrequencyScheduled))] string Frequency,
        string Time,
        [property: ApiEnum(typeof(System.DayOfWeek))] string? DayOfWeek,
        int? DayOfMonth,
        string Recipients,
        DateTime? NextRun = null,
        DateTime? LastRun = null,
        string? LastRunStatus = null);

    public sealed record ScheduleRequest(
        [property: ApiEnum(typeof(Enums.FrequencyScheduled))] string Frequency,
        string Time,
        [property: ApiEnum(typeof(System.DayOfWeek))] string? DayOfWeek,
        int? DayOfMonth,
        string Recipients);

    // ------------------------------------------------------------------ organisation

    public sealed record OrganisationDetailDto(int Id, string Name, int ConnectionCount, int UserCount);
    public sealed record OrganisationUpdateRequest(string Name);
    public sealed record MemberPermissionDto(int DatabaseId, string AccessType);

    /// <summary>
    /// A person with access to the organisation or one of its databases.
    /// <see cref="Status"/> is "active" for registered users and "pending" for
    /// invitations that have not been taken up yet.
    /// </summary>
    public sealed record MemberDto(
        string Email,
        bool IsOrganisationAdmin,
        List<MemberPermissionDto> Permissions,
        string Status = "active",
        string? Name = null);

    public sealed record InviteRequest(
        string Email,
        bool IsOrganisationAdmin,
        List<MemberPermissionDto>? DatabasePermissions);

    // ------------------------------------------------------------------ invitations

    public sealed record OrganisationInvitationDto(int Id, string OrganisationName, string InvitedByEmail);
    public sealed record DatabaseInvitationDto(int DatabaseId, string DatabaseName, string AccessType);
    public sealed record MyInvitationsDto(List<OrganisationInvitationDto> Organisations, List<DatabaseInvitationDto> Databases);

    // ------------------------------------------------------------------ auth & account

    public sealed record LoginRequest(string Email, string Password, bool RememberMe);

    public sealed record RegisterRequest(
        string FirstName,
        string LastName,
        string OrganisationName,
        string Email,
        string Password);

    public sealed record ForgotPasswordRequest(string Email);
    public sealed record ResetPasswordRequest(string Email, string Code, string Password);
    public sealed record ConfirmEmailRequest(string UserId, string Code);
    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

    public sealed record AccountDto(
        string Id,
        string FirstName,
        string LastName,
        string Email,
        bool EmailConfirmed,
        DateTime CreatedOn,
        OrganisationDto Organisation,
        List<AccountDatabaseAccessDto> OtherDatabases);

    /// <summary>Databases outside the user's own organisation they have been given access to.</summary>
    public sealed record AccountDatabaseAccessDto(int DatabaseId, string DatabaseName, string AccessType);

    // ------------------------------------------------------------------ per-connection access

    /// <summary>
    /// A row on a connection's Users tab. <see cref="Role"/> is "organisationAdmin" for
    /// members of the owning organisation (implicit full access, not editable here),
    /// otherwise the explicit access type (admin / reportBuilder / reportViewer).
    /// </summary>
    public sealed record ConnectionUserDto(string Email, string? Name, string Role, string Status);
    public sealed record ConnectionUserRequest(string Email, [property: ApiEnum(typeof(UserDatabaseTypes))] string AccessType);

    // ------------------------------------------------------------------ builder

    /// <summary>
    /// Runs an unsaved node graph (the visual builder / wizard live preview).
    /// <see cref="Nodes"/> is the Engine node list; <see cref="NodeId"/> the node to fetch.
    /// </summary>
    public sealed record PreviewRequest(
        System.Text.Json.JsonElement Nodes,
        string NodeId,
        int? Start,
        int? Length,
        // Only compile the SQL (for the builder's "Generated SQL" box); don't run it.
        bool SqlOnly = false,
        // The definition version the nodes are written in (missing = 1); older ones are upgraded.
        int? SchemaVersion = null);

    public sealed record PreviewResultsDto(
        string Status,
        List<string> Columns,
        List<string> ColumnTypes,
        List<IList<object>> Rows,
        long RowCount,
        string? Sql,
        long ElapsedMs)
    {
        public static PreviewResultsDto From(Models.QueryResponse data, string sql, long elapsedMs) =>
            new(data.Status, data.Columns.ToList(), data.ColumnTypes.ToList(), data.Rows.ToList(), data.RowCount, sql, elapsedMs);
    }
}
