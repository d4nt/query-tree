using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Identity;
using QueryTree.Models;

namespace QueryTree.Managers
{
    /// <summary>The outcome of an access change: an error message (nothing was changed), or what happened.</summary>
    /// <param name="Error">Why nothing was changed, or null.</param>
    /// <param name="ErrorField">The request field the error concerns: "email" or "databasePermissions".</param>
    /// <param name="Account">The registered account the email belongs to, if any.</param>
    /// <param name="Created">True when someone was given access they didn't have before.</param>
    public sealed record AccessChange(string? Error, string? ErrorField = null, ApplicationUser? Account = null, bool Created = false)
    {
        public static AccessChange Failed(string error, string field) => new(error, field);
        public static AccessChange Done(ApplicationUser? account, bool created) => new(null, null, account, created);
    }

    /// <summary>
    /// The rules for who can see an organisation's databases, shared by the JSON API and the
    /// legacy Team pages so they can't drift apart: inviting people, granting and revoking
    /// per-database roles, setting a member's access and removing a member.
    ///
    /// An organisation can only ever touch its own databases: rows a person holds on other
    /// organisations' databases are left alone, and a database id outside the organisation
    /// is rejected rather than granted. Input format (email syntax, role names) is the
    /// caller's job; these methods take parsed values.
    /// </summary>
    public class DatabaseAccessManager
    {
        private readonly ApplicationDbContext _db;
        private readonly ILookupNormalizer _normalizer;

        public DatabaseAccessManager(ApplicationDbContext db, ILookupNormalizer normalizer)
        {
            _db = db;
            _normalizer = normalizer;
        }

        /// <summary>The registered account with this email (any case), via Identity's indexed normalised email.</summary>
        public ApplicationUser? FindUserByEmail(string? email)
        {
            if (string.IsNullOrWhiteSpace(email)) return null;
            string normalized = _normalizer.NormalizeEmail(email.Trim());
            return _db.ApplicationUsers.FirstOrDefault(u => u.NormalizedEmail == normalized);
        }

        /// <summary>
        /// Looks up a registered user that <paramref name="caller"/> may manage: a member of
        /// the caller's organisation, someone with access to one of its databases, or someone
        /// with a pending invitation to it. Anyone else is treated as not found.
        /// </summary>
        public ApplicationUser? FindManageableUser(ApplicationUser caller, string email)
        {
            var target = FindUserByEmail(email);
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

            return HasPendingOrganisationInvite(orgId, target.Email);
        }

        private bool HasPendingOrganisationInvite(int organisationId, string? email)
        {
            string lower = Emails.Normalize(email);
            return _db.OrganisationInvites.Any(oi =>
                oi.OrganisationId == organisationId && oi.AcceptedOn == null && oi.RejectedOn == null && oi.InviteEmail.ToLower() == lower);
        }

        private void AddOrganisationInvite(ApplicationUser caller, string email)
        {
            _db.OrganisationInvites.Add(new OrganisationInvite
            {
                InviteEmail = Emails.Normalize(email),
                OrganisationId = caller.OrganisationId,
                CreatedOn = DateTime.Now,
                CreatedBy = caller
            });
        }

        /// <summary>
        /// Invites <paramref name="email"/> into the caller's organisation, either as an
        /// organisation admin (an organisation invitation) or with the given roles on its
        /// databases (replacing any role they already had on those databases), then saves.
        /// The email may belong to a registered account or not (a pending invitation).
        /// </summary>
        public AccessChange Invite(
            ApplicationUser caller,
            string email,
            bool asOrganisationAdmin,
            IReadOnlyCollection<(int DatabaseId, UserDatabaseTypes Access)> grants)
        {
            var account = FindUserByEmail(email);
            if (account != null && account.OrganisationId == caller.OrganisationId)
                return AccessChange.Failed("That user is already a member of your team.", "email");

            if (asOrganisationAdmin)
            {
                // Inviting again re-sends the email but doesn't add a second pending invitation.
                if (!HasPendingOrganisationInvite(caller.OrganisationId, email))
                    AddOrganisationInvite(caller, email);
            }
            else
            {
                var orgDatabaseIds = OrganisationDatabaseIds(caller.OrganisationId);
                if (grants.Any(g => !orgDatabaseIds.Contains(g.DatabaseId)))
                    return AccessChange.Failed("databaseId does not reference a database in your organisation.", "databasePermissions");

                foreach (var (databaseId, access) in grants)
                    SetRole(caller, databaseId, email, account, access);
            }

            _db.SaveChanges();
            return AccessChange.Done(account, created: true);
        }

        /// <summary>
        /// Gives <paramref name="email"/> a role on <paramref name="connection"/>, or changes
        /// the role they have, then saves. Members of the database's organisation already have
        /// full access and are refused. <see cref="AccessChange.Created"/> says whether this was
        /// new access (worth an invitation email) or a change of role.
        /// </summary>
        public AccessChange GrantDatabaseAccess(ApplicationUser caller, DatabaseConnection connection, string email, UserDatabaseTypes access)
        {
            var account = FindUserByEmail(email);
            if (account != null && account.OrganisationId == connection.OrganisationId)
                return AccessChange.Failed("This person is a member of the organisation and already has full access.", "email");

            bool created = SetRole(caller, connection.DatabaseConnectionID, email, account, access);
            _db.SaveChanges();
            return AccessChange.Done(account, created);
        }

        /// <summary>Removes every role (and pending invitation) <paramref name="email"/> has on one database. False when they had none.</summary>
        public bool RevokeDatabaseAccess(int databaseId, string email)
        {
            var account = FindUserByEmail(email);
            var rows = RowsFor(databaseId, email, account);
            if (rows.Count == 0) return false;

            _db.UserDatabaseConnections.RemoveRange(rows);
            _db.SaveChanges();
            return true;
        }

        /// <summary>
        /// The one place a per-database role row is written: updates the person's existing row
        /// (dropping duplicates) or adds one, for an account or for a pending email invitation.
        /// Returns true when a row was added. Does not save.
        /// </summary>
        private bool SetRole(ApplicationUser caller, int databaseId, string email, ApplicationUser? account, UserDatabaseTypes access)
        {
            var existing = RowsFor(databaseId, email, account);
            if (existing.Count > 0)
            {
                existing[0].Type = access;
                _db.UserDatabaseConnections.RemoveRange(existing.Skip(1));
                return false;
            }

            _db.UserDatabaseConnections.Add(new UserDatabaseConnection
            {
                DatabaseConnectionID = databaseId,
                Type = access,
                ApplicationUser = account,
                InviteEmail = account == null ? Emails.Normalize(email) : null,
                CreatedBy = caller,
                CreatedOn = DateTime.Now
            });
            return true;
        }

        private List<UserDatabaseConnection> RowsFor(int databaseId, string email, ApplicationUser? account)
        {
            string lower = Emails.Normalize(email);
            string? accountId = account?.Id;
            return _db.UserDatabaseConnections
                .Where(uc => uc.DatabaseConnectionID == databaseId &&
                             ((accountId != null && uc.ApplicationUserID == accountId) ||
                              (uc.InviteEmail != null && uc.InviteEmail.ToLower() == lower)))
                .ToList();
        }

        private HashSet<int> OrganisationDatabaseIds(int organisationId) => _db.DatabaseConnections
            .Where(d => d.OrganisationId == organisationId)
            .Select(d => d.DatabaseConnectionID)
            .ToHashSet();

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
            var orgDatabaseIds = OrganisationDatabaseIds(orgId);

            var current = _db.UserDatabaseConnections
                .Where(uc => uc.ApplicationUserID == target.Id && orgDatabaseIds.Contains(uc.DatabaseConnectionID))
                .ToList();

            if (isOrganisationAdmin)
            {
                _db.UserDatabaseConnections.RemoveRange(current);

                if (target.OrganisationId != orgId && !HasPendingOrganisationInvite(orgId, target.Email))
                    AddOrganisationInvite(caller, target.Email!);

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

        /// <summary>
        /// Takes <paramref name="email"/> out of the caller's organisation, then saves: a member
        /// is moved to a new organisation of their own, and their roles and pending invitations
        /// on the organisation's databases are removed. False when the email has no connection
        /// to the organisation.
        /// </summary>
        public bool RemoveMember(ApplicationUser caller, string email)
        {
            int orgId = caller.OrganisationId;
            string lower = Emails.Normalize(email);
            var target = FindUserByEmail(email);

            var orgInvites = _db.OrganisationInvites
                .Where(oi => oi.OrganisationId == orgId && oi.AcceptedOn == null && oi.RejectedOn == null && oi.InviteEmail.ToLower() == lower)
                .ToList();
            var rows = _db.UserDatabaseConnections
                .Where(uc => uc.DatabaseConnection.OrganisationId == orgId &&
                             ((target != null && uc.ApplicationUserID == target.Id) ||
                              (uc.ApplicationUserID == null && uc.InviteEmail.ToLower() == lower)))
                .ToList();
            bool member = target != null && target.OrganisationId == orgId;

            if (!member && orgInvites.Count == 0 && rows.Count == 0)
                return false;

            if (member)
            {
                var newOrganisation = new Organisation { CreatedOn = DateTime.Now };
                _db.Organisations.Add(newOrganisation);
                target!.Organisation = newOrganisation;
            }

            _db.OrganisationInvites.RemoveRange(orgInvites);
            _db.UserDatabaseConnections.RemoveRange(rows);
            _db.SaveChanges();
            return true;
        }
    }
}
