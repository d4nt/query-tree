using System;
using System.Collections.Generic;

namespace QueryTree.Api
{
    // ------------------------------------------------------------------ session

    public sealed record SessionUserDto(string Id, string FirstName, string LastName, string Email);
    public sealed record OrganisationDto(int Id, string Name);
    public sealed record SessionDto(SessionUserDto User, OrganisationDto Organisation);

    // ------------------------------------------------------------------ connections

    public sealed record ConnectionPermissionsDto(
        bool CanModifyQuery,
        bool CanModifyDatabase,
        bool CanManageAccess,
        bool CanDeleteDatabase);

    public sealed record ConnectionSummaryDto(
        int Id,
        string Name,
        string Type,
        string Server,
        int Port,
        string Username,
        string DatabaseName,
        string? Description,
        bool UseSsh,
        string? OrganisationName,
        int QueryCount,
        int ScheduledReportCount,
        ConnectionPermissionsDto Permissions);

    public sealed record ConnectionDto(
        int Id,
        string Name,
        string Type,
        string Server,
        int Port,
        string Username,
        string DatabaseName,
        string? Description,
        bool UseSsh,
        bool UseSshKey,
        string? SshServer,
        int? SshPort,
        string? SshUsername,
        int? SshKeyId,
        string? OrganisationName,
        DateTime CreatedOn,
        ConnectionPermissionsDto Permissions);

    public sealed record ConnectionCreateRequest(
        string Name,
        string Type,
        string Server,
        int Port,
        string Username,
        string DatabaseName,
        string? Description,
        string? Password,
        bool UseSsh,
        string? SshServer,
        int? SshPort,
        string? SshUsername,
        string? SshPassword,
        int? SshKeyId);

    /// <summary>
    /// Update request. <see cref="Password"/> / <see cref="SshPassword"/> are optional:
    /// when omitted the previously stored secret is kept.
    /// </summary>
    public sealed record ConnectionUpdateRequest(
        string Name,
        string Type,
        string Server,
        int Port,
        string Username,
        string DatabaseName,
        string? Description,
        string? Password,
        bool UseSsh,
        string? SshServer,
        int? SshPort,
        string? SshUsername,
        string? SshPassword,
        int? SshKeyId);

    public sealed record ConnectionTestRequest(
        string Type,
        string Server,
        int Port,
        string Username,
        string? Password,
        string DatabaseName,
        bool UseSsh,
        string? SshServer,
        int? SshPort,
        string? SshUsername,
        string? SshPassword,
        int? SshKeyId);

    public sealed record ConnectionTestResultDto(bool Ok, string? Error);
    public sealed record ConnectionStatusDto(string Status);

    public sealed record TableColumnDto(string Name, string DataType, bool IsPrimaryKey);
    public sealed record TableDto(string Name, string DisplayName, List<TableColumnDto> Columns);

    // ------------------------------------------------------------------ queries

    public sealed record QueryDto(
        int Id,
        string Name,
        string? Description,
        bool IsSimpleQuery,
        int ConnectionId,
        string? QueryDefinition,
        string? CreatedByEmail,
        DateTime? CreatedOn,
        string? LastEditedByEmail,
        DateTime? LastEditedOn,
        bool HasSchedule);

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
        long RowCount);

    // ------------------------------------------------------------------ schedule

    public sealed record ScheduleDto(
        string Frequency,
        string Time,
        string? DayOfWeek,
        int? DayOfMonth,
        string Recipients);

    public sealed record ScheduleRequest(
        string Frequency,
        string Time,
        string? DayOfWeek,
        int? DayOfMonth,
        string Recipients);

    // ------------------------------------------------------------------ organisation

    public sealed record OrganisationDetailDto(int Id, string Name, int ConnectionCount, int UserCount);
    public sealed record MemberPermissionDto(int DatabaseId, string AccessType);
    public sealed record MemberDto(string Email, bool IsOrganisationAdmin, List<MemberPermissionDto> Permissions);

    public sealed record InviteRequest(
        string Email,
        bool IsOrganisationAdmin,
        List<MemberPermissionDto>? DatabasePermissions);

    // ------------------------------------------------------------------ invitations

    public sealed record OrganisationInvitationDto(int Id, string OrganisationName, string InvitedByEmail);
    public sealed record DatabaseInvitationDto(int DatabaseId, string DatabaseName, string AccessType);
    public sealed record MyInvitationsDto(List<OrganisationInvitationDto> Organisations, List<DatabaseInvitationDto> Databases);
}
