using System;
using System.Collections.Generic;
using System.Linq;
using QueryTree.Models;

namespace QueryTree.Managers
{
    /// <summary>
    /// Rules for changing a team member's access to an organisation's databases, shared by
    /// the JSON API and the legacy Team pages so the two can't drift apart.
    ///
    /// An organisation can only ever touch its own databases: rows the member holds on
    /// other organisations' databases are left alone, and a database id outside the
    /// caller's organisation is rejected rather than granted.
    /// </summary>
    public class DatabaseAccessManager
    {
        private readonly ApplicationDbContext _db;

        public DatabaseAccessManager(ApplicationDbContext db)
        {
            _db = db;
        }

        /// <summary>
        /// Looks up a registered user that <paramref name="caller"/> may manage: a member of
        /// the caller's organisation, someone with access to one of its databases, or someone
        /// with a pending invitation to it. Anyone else is treated as not found.
        /// </summary>
        public ApplicationUser? FindManageableUser(ApplicationUser caller, string email)
        {
            string lower = Emails.Normalize(email);
            var target = _db.ApplicationUsers.FirstOrDefault(u => u.Email != null && u.Email.ToLower() == lower);
            return target != null && IsManageable(caller, target) ? target : null;
        }

        /// <summary><see cref="FindManageableUser"/> by account id (the legacy Team pages use ids).</summary>
        public ApplicationUser? FindManageableUserById(ApplicationUser caller, string? id)
        {
            var target = id == null ? null : _db.ApplicationUsers.FirstOrDefault(u => u.Id == id);
            return target != null && IsManageable(caller, target) ? target : null;
        }

        private bool IsManageable(ApplicationUser caller, ApplicationUser target)
        {
            int orgId = caller.OrganisationId;
            if (target.OrganisationId == orgId) return true;

            if (_db.UserDatabaseConnections.Any(uc => uc.ApplicationUserID == target.Id && uc.DatabaseConnection.OrganisationId == orgId))
                return true;

            string email = Emails.Normalize(target.Email);
            return _db.OrganisationInvites.Any(oi =>
                oi.OrganisationId == orgId && oi.AcceptedOn == null && oi.RejectedOn == null && oi.InviteEmail.ToLower() == email);
        }

        /// <summary>
        /// Sets <paramref name="target"/>'s access within the caller's organisation, then saves.
        /// Either invites them as an organisation admin (dropping their per-database rows), or
        /// makes their per-database rows match <paramref name="permissions"/> exactly: a
        /// database left out, or given a null access type, loses its row.
        /// Returns an error message (and changes nothing) when a database id is not one of
        /// the organisation's.
        /// </summary>
        public string? SetMemberAccess(
            ApplicationUser caller,
            ApplicationUser target,
            bool isOrganisationAdmin,
            IReadOnlyCollection<(int DatabaseId, UserDatabaseTypes? Access)> permissions)
        {
            int orgId = caller.OrganisationId;
            var orgDatabaseIds = _db.DatabaseConnections
                .Where(d => d.OrganisationId == orgId)
                .Select(d => d.DatabaseConnectionID)
                .ToHashSet();

            var current = _db.UserDatabaseConnections
                .Where(uc => uc.ApplicationUserID == target.Id && orgDatabaseIds.Contains(uc.DatabaseConnectionID))
                .ToList();

            if (isOrganisationAdmin)
            {
                _db.UserDatabaseConnections.RemoveRange(current);

                string email = Emails.Normalize(target.Email);
                bool alreadyMember = target.OrganisationId == orgId;
                bool alreadyInvited = _db.OrganisationInvites.Any(oi =>
                    oi.OrganisationId == orgId && oi.AcceptedOn == null && oi.RejectedOn == null && oi.InviteEmail.ToLower() == email);
                if (!alreadyMember && !alreadyInvited)
                {
                    _db.OrganisationInvites.Add(new OrganisationInvite
                    {
                        InviteEmail = email,
                        OrganisationId = orgId,
                        CreatedOn = DateTime.Now,
                        CreatedBy = caller
                    });
                }

                _db.SaveChanges();
                return null;
            }

            var wanted = new Dictionary<int, UserDatabaseTypes>();
            foreach (var (databaseId, access) in permissions)
            {
                if (access == null) continue;
                if (!orgDatabaseIds.Contains(databaseId))
                    return "databaseId does not reference a database in your organisation.";
                wanted[databaseId] = access.Value;
            }

            foreach (var row in current)
            {
                if (wanted.TryGetValue(row.DatabaseConnectionID, out var access))
                    row.Type = access;
                else
                    _db.UserDatabaseConnections.Remove(row);
            }

            foreach (var (databaseId, access) in wanted)
            {
                if (current.Any(uc => uc.DatabaseConnectionID == databaseId)) continue;
                _db.UserDatabaseConnections.Add(new UserDatabaseConnection
                {
                    ApplicationUser = target,
                    CreatedBy = caller,
                    CreatedOn = DateTime.Now,
                    DatabaseConnectionID = databaseId,
                    Type = access
                });
            }

            _db.SaveChanges();
            return null;
        }
    }
}
