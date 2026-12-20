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
    /// Organisation membership implies
    /// admin rights; per-database access is granted via UserDatabaseConnection rows.
    /// </summary>
    [Tags("Organisation")]
    public sealed class ApiV1OrganisationController : ApiV1Controller
    {
        private readonly IOrganisationInviteManager _inviteManager;
        private readonly DatabaseAccessManager _accessManager;

        public ApiV1OrganisationController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IOrganisationInviteManager inviteManager,
            DatabaseAccessManager accessManager)
            : base(dbContext, userManager)
        {
            _inviteManager = inviteManager;
            _accessManager = accessManager;
        }

        [HttpGet("/api/v1/organisation")]
        [ProducesResponseType<OrganisationDetailDto>(StatusCodes.Status200OK)]
        public IActionResult Detail()
        {
            var user = Me;

            var org = Db.Organisations.FirstOrDefault(o => o.OrganisationId == user.OrganisationId);

            return Ok(new OrganisationDetailDto(
                user.OrganisationId,
                org?.OrganisationName ?? string.Empty,
                Db.DatabaseConnections.Count(d => d.OrganisationId == user.OrganisationId),
                Db.ApplicationUsers.Count(u => u.OrganisationId == user.OrganisationId)));
        }

        /// <summary>Rename the caller's organisation (every organisation member is an admin of it).</summary>
        [HttpPut("/api/v1/organisation")]
        [ProducesResponseType<OrganisationDetailDto>(StatusCodes.Status200OK)]
        [ApiErrors(StatusCodes.Status404NotFound)]
        public IActionResult Update([FromBody] OrganisationUpdateRequest request)
        {
            var user = Me;

            if (string.IsNullOrWhiteSpace(request.Name))
                return Validation("Organisation name is required.", "name");

            var org = Db.Organisations.FirstOrDefault(o => o.OrganisationId == user.OrganisationId);
            if (org == null) return ResourceNotFound();

            org.OrganisationName = request.Name.Trim();
            Db.SaveChanges();

            return Detail();
        }

        [HttpGet("/api/v1/organisation/members")]
        [ProducesResponseType<List<MemberDto>>(StatusCodes.Status200OK)]
        public IActionResult Members()
        {
            var user = Me;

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
        [ProducesResponseType<EmailSentDto>(StatusCodes.Status201Created)]
        public IActionResult Invite([FromBody] InviteRequest request)
        {
            var user = Me;

            if (string.IsNullOrWhiteSpace(request.Email) || Emails.IsValid(request.Email) == false)
                return Validation("a valid email address is required.", "email");
            string inviteEmail = Emails.Normalize(request.Email);

            if (string.Compare(user.Email, inviteEmail, true) == 0)
                return Validation("You can't invite yourself.", "email");

            if (request.IsOrganisationAdmin == false &&
                (request.DatabasePermissions == null || request.DatabasePermissions.Any(d => d.AccessType != null) == false))
            {
                return Validation("You must give the user access to at least one database or make them an organisation admin.", "databasePermissions");
            }

            // Validate every requested permission before changing anything.
            var grants = new List<(int DatabaseId, UserDatabaseTypes Access)>();
            if (!request.IsOrganisationAdmin)
            {
                foreach (var permission in request.DatabasePermissions!.Where(p => p.AccessType != null))
                {
                    if (!ApiAccess.TryParse(permission.AccessType, out var accessType))
                        return Validation("accessType must be one of: admin, reportBuilder, reportViewer.", "databasePermissions");
                    grants.Add((permission.DatabaseId, accessType));
                }
            }

            var change = _accessManager.Invite(user, inviteEmail, request.IsOrganisationAdmin, grants);
            if (change.Error != null)
                return Validation(change.Error, change.ErrorField);

            bool registered = change.Account != null;
            string inviteUrl = SpaUrl(registered ? SpaLinks.Invitations() : SpaLinks.Register(inviteEmail));
            // The invitation is saved either way; a mail failure is reported, not fatal.
            bool emailSent = _inviteManager.TrySendInviteEmail(user.Email!, inviteEmail, registered, inviteUrl);

            return StatusCode(StatusCodes.Status201Created, new EmailSentDto(emailSent));
        }

        [HttpPut("/api/v1/organisation/members/{email}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public IActionResult UpdateMember(string email, [FromBody] InviteRequest request)
        {
            var user = Me;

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
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public IActionResult RemoveMember(string email)
        {
            var user = Me;

            if (string.IsNullOrWhiteSpace(email))
                return Validation("email is required.");

            // Removing yourself would move you into a new, empty organisation (as with UpdateMember).
            if (string.Compare(user.Email, email, true) == 0)
                return Validation("You can't remove yourself from your team.", "email");

            if (!_accessManager.RemoveMember(user, email))
                return ResourceNotFound();

            return NoContent();
        }
    }
}
