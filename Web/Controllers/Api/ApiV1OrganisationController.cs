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
        private readonly DatabaseAccessManager _accessManager;

        public ApiV1OrganisationController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager,
            IOrganisationInviteManager inviteManager,
            DatabaseAccessManager accessManager)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
            _inviteManager = inviteManager;
            _accessManager = accessManager;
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

            if (string.IsNullOrWhiteSpace(request.Email) || IsEmail(request.Email.Trim()) == false)
                return Validation("a valid email address is required.", "email");
            string inviteEmail = Emails.Normalize(request.Email);

            if (string.Compare(user.Email, inviteEmail, true) == 0)
                return Validation("You can't invite yourself.", "email");

            if (request.IsOrganisationAdmin == false &&
                (request.DatabasePermissions == null || request.DatabasePermissions.Any(d => d.AccessType != null) == false))
            {
                return Validation("You must give the user access to at least one database or make them an organisation admin.", "databasePermissions");
            }

            if (Db.ApplicationUsers.Any(u => u.Email.ToLower() == inviteEmail && u.OrganisationId == user.OrganisationId))
                return Validation("That user is already a member of your team.", "email");

            // Validate every requested permission before changing anything.
            var grants = new List<(int DatabaseId, UserDatabaseTypes Access)>();
            if (!request.IsOrganisationAdmin)
            {
                foreach (var permission in request.DatabasePermissions!.Where(p => p.AccessType != null))
                {
                    if (!ApiAccess.TryParse(permission.AccessType, out var accessType))
                        return Validation("accessType must be one of: admin, reportBuilder, reportViewer.", "databasePermissions");

                    if (!Db.DatabaseConnections.Any(d => d.DatabaseConnectionID == permission.DatabaseId && d.OrganisationId == user.OrganisationId))
                        return Validation("databaseId does not reference a database in your organisation.", "databasePermissions");

                    grants.Add((permission.DatabaseId, accessType));
                }
            }

            var targetUser = Db.ApplicationUsers.FirstOrDefault(u => u.Email != null && u.Email.ToLower() == inviteEmail);

            if (request.IsOrganisationAdmin)
            {
                Db.OrganisationInvites.Add(new OrganisationInvite
                {
                    InviteEmail = inviteEmail,
                    OrganisationId = user.OrganisationId,
                    CreatedOn = DateTime.Now,
                    CreatedBy = user
                });
            }
            else
            {
                string? targetUserId = targetUser?.Id;
                foreach (var (databaseId, accessType) in grants)
                {
                    // Replace any previous access row for this database.
                    Db.UserDatabaseConnections.RemoveWhere(uc => uc.DatabaseConnectionID == databaseId &&
                        (uc.ApplicationUserID == targetUserId || (uc.InviteEmail != null && uc.InviteEmail.ToLower() == inviteEmail)));

                    Db.UserDatabaseConnections.Add(new UserDatabaseConnection
                    {
                        CreatedBy = user,
                        CreatedOn = DateTime.Now,
                        DatabaseConnectionID = databaseId,
                        Type = accessType,
                        ApplicationUser = targetUser,
                        InviteEmail = targetUser == null ? inviteEmail : null
                    });
                }
            }

            Db.SaveChanges();

            string inviteUrl = SpaUrl(targetUser != null
                ? SpaLinks.Invitations()
                : SpaLinks.Register(inviteEmail));
            // The invitation is saved either way; a mail failure is reported, not fatal.
            bool emailSent = TrySendInvite(user.Email!, inviteEmail, targetUser != null, inviteUrl);

            return StatusCode(StatusCodes.Status201Created, new { emailSent });
        }

        [HttpPut("/api/v1/organisation/members/{email}")]
        public IActionResult UpdateMember(string email, [FromBody] InviteRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            if (string.Compare(user.Email, email, true) == 0)
                return Validation("You can't change your own membership.", "email");

            // Only people already connected to this organisation can be edited; anyone else
            // is "not found" (and their access elsewhere is never touched).
            var target = _accessManager.FindManageableUser(user, email);
            if (target == null) return ResourceNotFound();

            var permissions = new List<(int, UserDatabaseTypes?)>();
            foreach (var permission in request.DatabasePermissions ?? new List<MemberPermissionDto>())
            {
                if (permission.AccessType == null || permission.AccessType.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    permissions.Add((permission.DatabaseId, null));
                }
                else if (ApiAccess.TryParse(permission.AccessType, out var accessType))
                {
                    permissions.Add((permission.DatabaseId, accessType));
                }
                else
                {
                    return Validation("accessType must be one of: admin, reportBuilder, reportViewer, none.", "databasePermissions");
                }
            }

            var error = _accessManager.SetMemberAccess(user, target, request.IsOrganisationAdmin, permissions);
            if (error != null) return Validation(error, "databasePermissions");

            return Ok();
        }

        [HttpDelete("/api/v1/organisation/members/{email}")]
        public IActionResult RemoveMember(string email)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            if (string.IsNullOrWhiteSpace(email))
                return Validation("email is required.");

            email = Emails.Normalize(email);
            var target = Db.ApplicationUsers.FirstOrDefault(u => u.Email != null && u.Email.ToLower() == email);
            var orgInvite = Db.OrganisationInvites.FirstOrDefault(oi => oi.InviteEmail.ToLower() == email && oi.AcceptedOn == null && oi.RejectedOn == null && oi.OrganisationId == user.OrganisationId);
            var dbInvite = Db.UserDatabaseConnections.FirstOrDefault(uc => uc.ApplicationUserID == null && uc.DatabaseConnection.OrganisationId == user.OrganisationId && uc.InviteEmail.ToLower() == email);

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
                .Where(oi => oi.InviteEmail.ToLower() == email && oi.AcceptedOn == null && oi.RejectedOn == null && oi.OrganisationId == user.OrganisationId);
            if (invites.Any())
                Db.OrganisationInvites.RemoveRange(invites);

            var dbInvites = Db.UserDatabaseConnections
                .Where(uc => uc.ApplicationUserID == null && uc.DatabaseConnection.OrganisationId == user.OrganisationId && uc.InviteEmail.ToLower() == email);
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
