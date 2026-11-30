using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using QueryTree.Models;

namespace QueryTree.Managers
{
    /// <summary>A pending invitation to join an organisation, as shown to the invitee.</summary>
    public sealed record PendingOrganisationInvite(int InviteId, string OrganisationName, string InvitedBy);

    /// <summary>
    /// Invitations addressed to a user's email address: listing them, accepting or declining
    /// them, and claiming database invitations when the address registers. Invitations are
    /// matched to the email in any case. (Sending invitations is <see cref="DatabaseAccessManager"/>.)
    /// </summary>
    public class InvitationManager
    {
        private readonly ApplicationDbContext _db;

        public InvitationManager(ApplicationDbContext db)
        {
            _db = db;
        }

        private IQueryable<OrganisationInvite> PendingOrganisationInvitesQuery(ApplicationUser user)
        {
            string lower = Emails.Normalize(user.Email);
            return _db.OrganisationInvites.Where(oi => oi.AcceptedOn == null && oi.RejectedOn == null && oi.InviteEmail.ToLower() == lower);
        }

        private IQueryable<UserDatabaseConnection> PendingDatabaseInvitesQuery(ApplicationUser user)
        {
            string lower = Emails.Normalize(user.Email);
            return _db.UserDatabaseConnections.Where(uc => uc.ApplicationUserID == null && uc.InviteEmail != null && uc.InviteEmail.ToLower() == lower);
        }

        /// <summary>One entry per inviting organisation (several invitations from one organisation show once).</summary>
        public List<PendingOrganisationInvite> PendingOrganisationInvites(ApplicationUser user)
        {
            var rows = PendingOrganisationInvitesQuery(user)
                .Join(_db.Organisations, oi => oi.OrganisationId, o => o.OrganisationId,
                    (oi, o) => new { oi.OrganisationInviteId, oi.OrganisationId, o.OrganisationName, InvitedBy = oi.CreatedBy.Email })
                .ToList();

            return rows
                .GroupBy(r => r.OrganisationId)
                .Select(g => new PendingOrganisationInvite(
                    g.Min(r => r.OrganisationInviteId),
                    g.First().OrganisationName,
                    g.Select(r => r.InvitedBy).Where(e => e != null).OrderBy(e => e).FirstOrDefault() ?? string.Empty))
                .ToList();
        }

        /// <summary>Pending database invitations, with their database loaded.</summary>
        public List<UserDatabaseConnection> PendingDatabaseInvites(ApplicationUser user) =>
            PendingDatabaseInvitesQuery(user).Include(uc => uc.DatabaseConnection).ToList();

        /// <summary>
        /// Moves <paramref name="user"/> into the inviting organisation, then saves. Mirrors the
        /// legacy flow: if they were the only member of their current organisation its databases
        /// move with them; otherwise they leave them behind (and lose their roles on them).
        /// Their other pending organisation invitations are declined. False when there is no
        /// such pending invitation for them.
        /// </summary>
        public bool AcceptOrganisationInvite(ApplicationUser user, int inviteId)
        {
            var invite = PendingOrganisationInvitesQuery(user).FirstOrDefault(oi => oi.OrganisationInviteId == inviteId);
            var organisation = invite == null ? null : _db.Organisations.FirstOrDefault(o => o.OrganisationId == invite.OrganisationId);
            if (invite == null || organisation == null) return false;

            var databases = _db.DatabaseConnections.Where(d => d.OrganisationId == user.OrganisationId).ToList();
            bool soleMember = !_db.ApplicationUsers.Any(u => u.OrganisationId == user.OrganisationId && u.Id != user.Id);
            var databaseIds = databases.Select(d => d.DatabaseConnectionID).ToList();

            _db.UserDatabaseConnections.RemoveRange(_db.UserDatabaseConnections
                .Where(uc => uc.ApplicationUserID == user.Id && databaseIds.Contains(uc.DatabaseConnectionID)));
            if (soleMember)
            {
                foreach (var database in databases) database.Organisation = organisation;
            }

            user.OrganisationId = organisation.OrganisationId;
            invite.AcceptedOn = DateTime.Now;
            foreach (var other in PendingOrganisationInvitesQuery(user).Where(oi => oi.OrganisationInviteId != inviteId))
                other.RejectedOn = DateTime.Now;

            _db.SaveChanges();
            return true;
        }

        /// <summary>Declines one pending organisation invitation. False when there is no such invitation for them.</summary>
        public bool DeclineOrganisationInvite(ApplicationUser user, int inviteId)
        {
            var invite = PendingOrganisationInvitesQuery(user).FirstOrDefault(oi => oi.OrganisationInviteId == inviteId);
            if (invite == null) return false;

            invite.RejectedOn = DateTime.Now;
            _db.SaveChanges();
            return true;
        }

        /// <summary>
        /// Takes up the pending invitation(s) to one database, keeping the most privileged role.
        /// False when there is none.
        /// </summary>
        public bool AcceptDatabaseInvite(ApplicationUser user, int databaseId)
        {
            var invites = PendingDatabaseInvitesQuery(user).Where(uc => uc.DatabaseConnectionID == databaseId).ToList();
            if (invites.Count == 0) return false;

            // Admin=1 < ReportBuilder=2 < ReportViewer=3: the lowest value is the most privileged.
            var keep = invites.OrderBy(uc => (int)uc.Type).First();
            keep.ApplicationUserID = user.Id;
            keep.InviteEmail = null;
            _db.UserDatabaseConnections.RemoveRange(invites.Where(uc => uc != keep));

            _db.SaveChanges();
            return true;
        }

        /// <summary>Declines the pending invitation(s) to one database. False when there is none.</summary>
        public bool DeclineDatabaseInvite(ApplicationUser user, int databaseId)
        {
            var invites = PendingDatabaseInvitesQuery(user).Where(uc => uc.DatabaseConnectionID == databaseId).ToList();
            if (invites.Count == 0) return false;

            _db.UserDatabaseConnections.RemoveRange(invites);
            _db.SaveChanges();
            return true;
        }

        /// <summary>
        /// A new account takes over the database invitations sent to its address before it
        /// registered, then saves. (Organisation invitations stay pending for them to accept.)
        /// </summary>
        public void ClaimDatabaseInvites(ApplicationUser user)
        {
            foreach (var invitation in PendingDatabaseInvitesQuery(user))
            {
                invitation.InviteEmail = null;
                invitation.ApplicationUserID = user.Id;
            }
            _db.SaveChanges();
        }
    }
}
