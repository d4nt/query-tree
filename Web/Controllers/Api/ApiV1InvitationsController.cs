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
    /// Invitations addressed to the current user: list, and accept / decline
    /// (organisation invitations and pending database invitations).
    /// </summary>
    public sealed class ApiV1InvitationsController : ApiV1Controller
    {
        public ApiV1InvitationsController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
        }

        [HttpGet("/api/v1/invitations")]
        public IActionResult Mine()
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var organisations = Db.OrganisationInvites
                .Include(oi => oi.CreatedBy)
                .Where(oi => oi.AcceptedOn == null && oi.RejectedOn == null)
                .ToList()
                .Where(oi => string.Compare(oi.InviteEmail, user.Email, StringComparison.OrdinalIgnoreCase) == 0)
                .GroupBy(oi => oi.OrganisationId)
                .Select(grp =>
                {
                    var org = Db.Organisations.First(o => o.OrganisationId == grp.Key);
                    return new OrganisationInvitationDto(
                        grp.First().OrganisationInviteId,
                        org.OrganisationName,
                        grp.Select(g => g.CreatedBy?.Email).Where(e => e != null).Distinct().OrderBy(e => e).FirstOrDefault() ?? string.Empty);
                })
                .ToList();

            var databases = Db.UserDatabaseConnections
                .Include(uc => uc.DatabaseConnection)
                    .ThenInclude(c => c.Organisation)
                .Where(uc => uc.ApplicationUserID == null)
                .ToList()
                .Where(uc => string.Compare(uc.InviteEmail, user.Email, StringComparison.OrdinalIgnoreCase) == 0)
                .Select(uc => new DatabaseInvitationDto(
                    uc.DatabaseConnectionID,
                    uc.DatabaseConnection?.Name ?? string.Empty,
                    ApiAccess.ToApi(uc.Type)))
                .ToList();

            return Ok(new MyInvitationsDto(organisations, databases));
        }

        /// <summary>
        /// Accept an invitation to join another organisation. Mirrors the legacy flow: if the
        /// caller is the only member of their current organisation, its databases move with
        /// them; otherwise they leave those databases behind. Other pending organisation
        /// invitations for the caller are declined.
        /// </summary>
        [HttpPost("/api/v1/invitations/organisations/{id:int}/accept")]
        public IActionResult AcceptOrganisation(int id)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var invite = FindOrganisationInvite(user, id);
            if (invite == null) return ResourceNotFound();

            var organisation = Db.Organisations.FirstOrDefault(o => o.OrganisationId == invite.OrganisationId);
            if (organisation == null) return ResourceNotFound();

            var databases = Db.DatabaseConnections.Where(d => d.OrganisationId == user.OrganisationId).ToList();
            bool soleMember = Db.ApplicationUsers.Any(u => u.OrganisationId == user.OrganisationId && u.Id != user.Id) == false;

            foreach (var database in databases)
            {
                Db.UserDatabaseConnections.RemoveWhere(uc => uc.DatabaseConnectionID == database.DatabaseConnectionID && uc.ApplicationUserID == user.Id);
                if (soleMember)
                {
                    database.Organisation = organisation;
                }
            }

            user.OrganisationId = organisation.OrganisationId;
            invite.AcceptedOn = DateTime.Now;

            string lowerEmail = user.Email!.ToLower();
            foreach (var other in Db.OrganisationInvites.Where(oi =>
                         oi.InviteEmail.ToLower() == lowerEmail &&
                         oi.OrganisationInviteId != invite.OrganisationInviteId &&
                         oi.AcceptedOn == null && oi.RejectedOn == null))
            {
                other.RejectedOn = DateTime.Now;
            }

            Db.SaveChanges();
            return NoContent();
        }

        [HttpPost("/api/v1/invitations/organisations/{id:int}/decline")]
        public IActionResult DeclineOrganisation(int id)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var invite = FindOrganisationInvite(user, id);
            if (invite == null) return ResourceNotFound();

            invite.RejectedOn = DateTime.Now;
            Db.SaveChanges();
            return NoContent();
        }

        /// <summary>Take up a pending database invitation addressed to the caller's email.</summary>
        [HttpPost("/api/v1/invitations/databases/{databaseId:int}/accept")]
        public IActionResult AcceptDatabase(int databaseId)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var invites = FindDatabaseInvites(user, databaseId);
            if (invites.Count == 0) return ResourceNotFound();

            // Keep the most privileged pending grant (Admin=1 < Builder=2 < Viewer=3).
            var keep = invites.OrderBy(uc => (int)uc.Type).First();
            keep.ApplicationUserID = user.Id;
            keep.InviteEmail = null;
            Db.UserDatabaseConnections.RemoveRange(invites.Where(uc => uc != keep));

            Db.SaveChanges();
            return NoContent();
        }

        [HttpPost("/api/v1/invitations/databases/{databaseId:int}/decline")]
        public IActionResult DeclineDatabase(int databaseId)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var invites = FindDatabaseInvites(user, databaseId);
            if (invites.Count == 0) return ResourceNotFound();

            Db.UserDatabaseConnections.RemoveRange(invites);
            Db.SaveChanges();
            return NoContent();
        }

        private OrganisationInvite? FindOrganisationInvite(ApplicationUser user, int id)
        {
            string lowerEmail = (user.Email ?? string.Empty).ToLower();
            return Db.OrganisationInvites.FirstOrDefault(oi =>
                oi.OrganisationInviteId == id &&
                oi.InviteEmail.ToLower() == lowerEmail &&
                oi.AcceptedOn == null && oi.RejectedOn == null);
        }

        private List<UserDatabaseConnection> FindDatabaseInvites(ApplicationUser user, int databaseId)
        {
            string lowerEmail = (user.Email ?? string.Empty).ToLower();
            return Db.UserDatabaseConnections
                .Where(uc => uc.DatabaseConnectionID == databaseId &&
                             uc.ApplicationUserID == null &&
                             uc.InviteEmail != null && uc.InviteEmail.ToLower() == lowerEmail)
                .ToList();
        }
    }
}
