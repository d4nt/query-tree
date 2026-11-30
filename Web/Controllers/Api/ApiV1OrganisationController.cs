using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Current organisation, its members and invitations.
    /// Mirrors the rules of the legacy TeamController: organisation membership implies
    /// admin rights; per-database access is granted via UserDatabaseConnection rows.
    /// </summary>
    public sealed class ApiV1OrganisationController : ApiV1Controller
    {
        private readonly IOrganisationInviteManager _inviteManager;

        public ApiV1OrganisationController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager,
            IOrganisationInviteManager inviteManager)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
            _inviteManager = inviteManager;
        }

        [HttpGet("/api/v1/organisation")]
        public IActionResult Detail()
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var org = Db.Organisations.FirstOrDefault(o => o.OrganisationId == user.OrganisationId);

            return Ok(new OrganisationDetailDto(
                user.OrganisationId,
                org?.OrganisationName ?? string.Empty,
                Db.DatabaseConnections.Count(d => d.OrganisationId == user.OrganisationId),
                Db.ApplicationUsers.Count(u => u.OrganisationId == user.OrganisationId)));
        }

        /// <summary>Rename the caller's organisation (every organisation member is an admin of it).</summary>
        [HttpPut("/api/v1/organisation")]
        public IActionResult Update([FromBody] OrganisationUpdateRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            if (string.IsNullOrWhiteSpace(request.Name))
                return Validation("Organisation name is required.", "name");

            var org = Db.Organisations.FirstOrDefault(o => o.OrganisationId == user.OrganisationId);
            if (org == null) return ResourceNotFound();

            org.OrganisationName = request.Name.Trim();
            Db.SaveChanges();

            return Detail();
        }

        [HttpGet("/api/v1/organisation/members")]
        public IActionResult Members()
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            int orgId = user.OrganisationId;

            // Emails that count as organisation members (org users + pending org invites).
            var orgEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var email in Db.ApplicationUsers.Where(u => u.OrganisationId == orgId).Select(u => u.Email))
            {
                if (email != null) orgEmails.Add(email);
            }
            var pendingOrgInvites = Db.OrganisationInvites
                .Where(oi => oi.OrganisationId == orgId && oi.AcceptedOn == null && oi.RejectedOn == null)
                .ToList();
            foreach (var invite in pendingOrgInvites)
            {
                orgEmails.Add(invite.InviteEmail);
            }

            // Per-database access rows within this organisation, grouped by email.
            var permissionGrps = Db.DatabaseConnections
                .Where(d => d.OrganisationId == orgId)
                .Join(Db.UserDatabaseConnections, d => d.DatabaseConnectionID, uc => uc.DatabaseConnectionID, (db, uc) => uc)
                .Select(uc => new
                {
                    Email = uc.ApplicationUser != null ? uc.ApplicationUser.Email : uc.InviteEmail,
                    Type = uc.Type,
                    DatabaseId = uc.DatabaseConnectionID,
                    DatabaseName = uc.DatabaseConnection.Name,
                })
                .ToLookup(x => x.Email, StringComparer.OrdinalIgnoreCase);

            // Registered accounts among everyone listed, for display names and pending status.
            var listedEmails = orgEmails.Concat(permissionGrps.Select(g => g.Key)).Where(e => e != null).Select(e => e.ToLower()).Distinct().ToList();
            var registered = Db.ApplicationUsers
                .Where(u => u.Email != null && listedEmails.Contains(u.Email.ToLower()))
                .ToList()
                .ToDictionary(u => u.Email!, StringComparer.OrdinalIgnoreCase);

            MemberDto Member(string email, bool isOrgAdmin, List<MemberPermissionDto> permissions)
            {
                registered.TryGetValue(email, out var account);
                // An org invite is pending until accepted, even if the invitee already has an account elsewhere.
                bool inOrg = account != null && (account.OrganisationId == orgId || isOrgAdmin == false);
                string? name = account == null ? null : $"{account.FirstName} {account.LastName}".Trim();
                return new MemberDto(email, isOrgAdmin, permissions, inOrg ? "active" : "pending", string.IsNullOrEmpty(name) ? null : name);
            }

            var result = new List<MemberDto>();

            foreach (var grp in permissionGrps)
            {
                result.Add(Member(
                    grp.Key,
                    orgEmails.Contains(grp.Key),
                    grp
                        .OrderBy(p => p.DatabaseName)
                        .Select(p => new MemberPermissionDto(p.DatabaseId, ApiAccess.ToApi(p.Type)))
                        .ToList()));
            }

            // Organisation members (and pending org invites) without explicit database rows.
            foreach (var email in orgEmails)
            {
                if (permissionGrps.Contains(email) == false)
                {
                    result.Add(Member(email, true, new List<MemberPermissionDto>()));
                }
            }

            return Ok(result
                .OrderByDescending(m => m.IsOrganisationAdmin)
                .ThenBy(m => m.Email)
                .ToList());
        }

        [HttpPost("/api/v1/organisation/invites")]
        public IActionResult Invite([FromBody] InviteRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            if (string.IsNullOrWhiteSpace(request.Email) || IsEmail(request.Email) == false)
                return Validation("a valid email address is required.", "email");

            if (string.Compare(user.Email, request.Email, true) == 0)
                return Validation("You can't invite yourself.", "email");

            if (request.IsOrganisationAdmin == false &&
                (request.DatabasePermissions == null || request.DatabasePermissions.Any(d => d.AccessType != null) == false))
            {
                return Validation("You must give the user access to at least one database or make them an organisation admin.", "databasePermissions");
            }

            if (Db.ApplicationUsers.Any(u => u.Email.ToLower() == request.Email.ToLower() && u.OrganisationId == user.OrganisationId))
                return Validation("That user is already a member of your team.", "email");

            var targetUser = Db.ApplicationUsers.AsEnumerable().FirstOrDefault(u => string.Compare(u.Email, request.Email, true) == 0);

            if (request.IsOrganisationAdmin)
            {
                Db.OrganisationInvites.Add(new OrganisationInvite
                {
                    InviteEmail = request.Email,
                    OrganisationId = user.OrganisationId,
                    CreatedOn = DateTime.Now,
                    CreatedBy = user
                });
            }
            else
            {
                foreach (var permission in request.DatabasePermissions.Where(p => p.AccessType != null))
                {
                    if (System.Enum.TryParse<UserDatabaseTypes>(permission.AccessType, ignoreCase: true, out var accessType) == false)
                    {
                        return Validation("accessType must be one of: admin, reportBuilder, reportViewer.", "databasePermissions");
                    }

                    var connection = Db.DatabaseConnections.FirstOrDefault(d => d.DatabaseConnectionID == permission.DatabaseId && d.OrganisationId == user.OrganisationId);
                    if (connection == null)
                        return Validation("databaseId does not reference a database in your organisation.", "databasePermissions");

                    // Remove any previous access rows for this database
                    string? targetUserId = targetUser?.Id;
                    string lowerEmail = request.Email.ToLower();
                    var previousPermissions = Db.UserDatabaseConnections
                        .Where(uc => uc.DatabaseConnectionID == permission.DatabaseId && (uc.ApplicationUserID == targetUserId || (uc.InviteEmail != null && uc.InviteEmail.ToLower() == lowerEmail)));
                    if (previousPermissions.Any())
                        Db.UserDatabaseConnections.RemoveRange(previousPermissions);

                    Db.UserDatabaseConnections.Add(new UserDatabaseConnection
                    {
                        CreatedBy = user,
                        CreatedOn = DateTime.Now,
                        DatabaseConnectionID = permission.DatabaseId,
                        Type = accessType,
                        ApplicationUser = targetUser,
                        InviteEmail = targetUser == null ? request.Email : null
                    });
                }
            }

            Db.SaveChanges();

            string inviteUrl = SpaUrl(targetUser != null
                ? SpaLinks.Invitations()
                : SpaLinks.Register(request.Email));
            // The invitation is saved either way; a mail failure is reported, not fatal.
            bool emailSent = TrySendInvite(user.Email!, request.Email, targetUser != null, inviteUrl);

            return StatusCode(StatusCodes.Status201Created, new { emailSent });
        }

        [HttpPut("/api/v1/organisation/members/{email}")]
        public IActionResult UpdateMember(string email, [FromBody] InviteRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var target = Db.ApplicationUsers.AsEnumerable().FirstOrDefault(u => string.Compare(u.Email, email, true) == 0);
            if (target == null) return ResourceNotFound();

            if (string.Compare(user.Email, email, true) == 0)
                return Validation("You can't change your own membership.", "email");

            var currentConnections = Db.UserDatabaseConnections.Where(uc => uc.ApplicationUserID == target.Id).ToList();

            if (request.IsOrganisationAdmin)
            {
                // Promote to organisation admin: drop per-database rows and re-invite as admin.
                Db.UserDatabaseConnections.RemoveWhere(uc => uc.ApplicationUserID == target.Id && uc.DatabaseConnection.OrganisationId == user.OrganisationId);

                Db.OrganisationInvites.Add(new OrganisationInvite
                {
                    InviteEmail = target.Email,
                    OrganisationId = user.OrganisationId,
                    CreatedOn = DateTime.Now,
                    CreatedBy = user
                });
            }
            else
            {
                var permissions = request.DatabasePermissions ?? new List<MemberPermissionDto>();

                foreach (var connection in currentConnections)
                {
                    var permission = permissions.FirstOrDefault(p => p.DatabaseId == connection.DatabaseConnectionID);
                    if (permission == null || permission.AccessType == null || permission.AccessType.Equals("None", StringComparison.OrdinalIgnoreCase))
                    {
                        Db.UserDatabaseConnections.Remove(connection);
                    }
                    else if (System.Enum.TryParse<UserDatabaseTypes>(permission.AccessType, ignoreCase: true, out var accessType) && accessType != connection.Type)
                    {
                        connection.Type = accessType;
                    }
                }

                var newPermissions = permissions
                    .Where(p => p.AccessType != null &&
                               p.AccessType.Equals("None", StringComparison.OrdinalIgnoreCase) == false &&
                               currentConnections.Any(uc => uc.DatabaseConnectionID == p.DatabaseId) == false);

                foreach (var permission in newPermissions)
                {
                    if (System.Enum.TryParse<UserDatabaseTypes>(permission.AccessType, ignoreCase: true, out var accessType) == false)
                    {
                        return Validation("accessType must be one of: admin, reportBuilder, reportViewer.", "databasePermissions");
                    }

                    Db.UserDatabaseConnections.Add(new UserDatabaseConnection
                    {
                        ApplicationUser = target,
                        CreatedBy = user,
                        CreatedOn = DateTime.Now,
                        DatabaseConnectionID = permission.DatabaseId,
                        Type = accessType
                    });
                }
            }

            Db.SaveChanges();

            return Ok();
        }

        [HttpDelete("/api/v1/organisation/members/{email}")]
        public IActionResult RemoveMember(string email)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            if (string.IsNullOrWhiteSpace(email))
                return Validation("email is required.");

            var target = Db.ApplicationUsers.AsEnumerable().FirstOrDefault(u => string.Compare(u.Email, email, true) == 0);
            var orgInvite = Db.OrganisationInvites.FirstOrDefault(oi => oi.InviteEmail == email && oi.AcceptedOn == null && oi.RejectedOn == null && oi.OrganisationId == user.OrganisationId);
            var dbInvite = Db.UserDatabaseConnections.FirstOrDefault(uc => uc.ApplicationUserID == null && uc.DatabaseConnection.OrganisationId == user.OrganisationId && uc.InviteEmail == email);

            if (target == null && orgInvite == null && dbInvite == null)
                return ResourceNotFound();

            if (target != null)
            {
                if (target.OrganisationId == user.OrganisationId)
                {
                    // Take the user off our organisation and give them a new one.
                    var newOrganisation = new Organisation { CreatedOn = DateTime.Now };
                    Db.Organisations.Add(newOrganisation);
                    Db.SaveChanges();
                    target.OrganisationId = newOrganisation.OrganisationId;
                }

                var dbPermissions = Db.UserDatabaseConnections
                    .Where(uc => uc.ApplicationUserID == target.Id && uc.DatabaseConnection.OrganisationId == user.OrganisationId);
                if (dbPermissions.Any())
                    Db.UserDatabaseConnections.RemoveRange(dbPermissions);
            }

            var invites = Db.OrganisationInvites
                .Where(oi => oi.InviteEmail == email && oi.AcceptedOn == null && oi.RejectedOn == null && oi.OrganisationId == user.OrganisationId);
            if (invites.Any())
                Db.OrganisationInvites.RemoveRange(invites);

            var dbInvites = Db.UserDatabaseConnections
                .Where(uc => uc.ApplicationUserID == null && uc.DatabaseConnection.OrganisationId == user.OrganisationId && uc.InviteEmail == email);
            if (dbInvites.Any())
                Db.UserDatabaseConnections.RemoveRange(dbInvites);

            Db.SaveChanges();

            return NoContent();
        }

        // --------------------------------------------------------------------- helpers

        private bool TrySendInvite(string from, string to, bool registered, string url)
        {
            try
            {
                _inviteManager.SendInviteEmail(from, to, registered, url);
                return true;
            }
            catch (Exception ex)
            {
                HttpContext.RequestServices.GetService<Microsoft.Extensions.Logging.ILogger<ApiV1OrganisationController>>()
                    ?.LogWarning(ex, "Invitation email to {Email} could not be sent", to);
                return false;
            }
        }

        private static bool IsEmail(string value)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(
                value,
                @"^([a-zA-Z0-9_\-\.]+)@((\[[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\.)|(([a-zA-Z0-9\-]+\.)+))([a-zA-Z]{2,}|[0-9]{1,3})(\]?)$");
        }
    }
}
