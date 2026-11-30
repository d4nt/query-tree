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
    /// A connection's Users tab: who can see this database and with which role.
    /// Members of the owning organisation have implicit full access and are listed
    /// read-only; everyone else has an explicit admin / reportBuilder / reportViewer row,
    /// which may still be a pending invitation for an unregistered email address.
    /// </summary>
    public sealed class ApiV1ConnectionUsersController : ApiV1Controller
    {
        private readonly IOrganisationInviteManager _inviteManager;

        public ApiV1ConnectionUsersController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager,
            IOrganisationInviteManager inviteManager)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
            _inviteManager = inviteManager;
        }

        [HttpGet("/api/v1/connections/{id:int}/users")]
        public IActionResult List(int id)
        {
            if (CurrentUser == null) return Unauthorized();

            var connection = Db.DatabaseConnections.FirstOrDefault(d => d.DatabaseConnectionID == id);
            if (connection == null || UserCanManageAccess(connection) == false)
                return ResourceNotFound();

            var result = new List<ConnectionUserDto>();

            foreach (var member in Db.ApplicationUsers.Where(u => u.OrganisationId == connection.OrganisationId).OrderBy(u => u.Email).ToList())
            {
                result.Add(new ConnectionUserDto(member.Email ?? string.Empty, DisplayName(member), "organisationAdmin", "active"));
            }

            var rows = Db.UserDatabaseConnections
                .Include(uc => uc.ApplicationUser)
                .Where(uc => uc.DatabaseConnectionID == id)
                .ToList();

            foreach (var row in rows.OrderBy(r => r.ApplicationUser?.Email ?? r.InviteEmail))
            {
                var email = row.ApplicationUser?.Email ?? row.InviteEmail;
                if (email == null || result.Any(r => string.Equals(r.Email, email, StringComparison.OrdinalIgnoreCase)))
                    continue;

                result.Add(new ConnectionUserDto(
                    email,
                    row.ApplicationUser != null ? DisplayName(row.ApplicationUser) : null,
                    ApiAccess.ToApi(row.Type),
                    row.ApplicationUser != null ? "active" : "pending"));
            }

            return Ok(result);
        }

        /// <summary>
        /// Grant or change a person's role on this database. Unknown email addresses get a
        /// pending invitation (and an email with a sign-up link).
        /// </summary>
        [HttpPut("/api/v1/connections/{id:int}/users")]
        public IActionResult Upsert(int id, [FromBody] ConnectionUserRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var connection = Db.DatabaseConnections.FirstOrDefault(d => d.DatabaseConnectionID == id);
            if (connection == null || UserCanManageAccess(connection) == false)
                return ResourceNotFound();

            if (!ApiV1AuthController.IsEmail(request.Email?.Trim() ?? string.Empty))
                return Validation("Enter a valid email address.", "email");
            if (!ApiAccess.TryParse(request.AccessType, out var accessType))
                return Validation("accessType must be one of: admin, reportBuilder, reportViewer.", "accessType");

            var email = Emails.Normalize(request.Email);
            var lowerEmail = email;
            var target = Db.ApplicationUsers.FirstOrDefault(u => u.Email != null && u.Email.ToLower() == lowerEmail);

            if (target != null && target.OrganisationId == connection.OrganisationId)
                return Validation("This person is a member of the organisation and already has full access.", "email");

            var existing = Db.UserDatabaseConnections
                .Where(uc => uc.DatabaseConnectionID == id &&
                             ((target != null && uc.ApplicationUserID == target.Id) ||
                              (uc.InviteEmail != null && uc.InviteEmail.ToLower() == lowerEmail)))
                .ToList();

            if (existing.Count > 0)
            {
                existing[0].Type = accessType;
                Db.UserDatabaseConnections.RemoveRange(existing.Skip(1));
                Db.SaveChanges();
                return NoContent();
            }

            Db.UserDatabaseConnections.Add(new UserDatabaseConnection
            {
                DatabaseConnectionID = id,
                Type = accessType,
                ApplicationUser = target,
                InviteEmail = target == null ? email : null,
                CreatedBy = user,
                CreatedOn = DateTime.Now
            });
            Db.SaveChanges();

            var url = SpaUrl(target != null ? SpaLinks.Connection(id) : SpaLinks.Register(email));
            bool emailSent;
            try
            {
                _inviteManager.SendInviteEmail(user.Email!, email, target != null, url);
                emailSent = true;
            }
            catch (Exception)
            {
                // Access is granted either way; the client tells the user the email didn't go out.
                emailSent = false;
            }

            return Ok(new { emailSent });
        }

        [HttpDelete("/api/v1/connections/{id:int}/users/{email}")]
        public IActionResult Remove(int id, string email)
        {
            if (CurrentUser == null) return Unauthorized();

            var connection = Db.DatabaseConnections.FirstOrDefault(d => d.DatabaseConnectionID == id);
            if (connection == null || UserCanManageAccess(connection) == false)
                return ResourceNotFound();

            var lowerEmail = (email ?? string.Empty).ToLower();
            var rows = Db.UserDatabaseConnections
                .Include(uc => uc.ApplicationUser)
                .Where(uc => uc.DatabaseConnectionID == id &&
                             ((uc.ApplicationUser != null && uc.ApplicationUser.Email!.ToLower() == lowerEmail) ||
                              (uc.InviteEmail != null && uc.InviteEmail.ToLower() == lowerEmail)))
                .ToList();

            if (rows.Count == 0) return ResourceNotFound();

            Db.UserDatabaseConnections.RemoveRange(rows);
            Db.SaveChanges();
            return NoContent();
        }

        private static string? DisplayName(ApplicationUser u)
        {
            var name = $"{u.FirstName} {u.LastName}".Trim();
            return name.Length == 0 ? null : name;
        }
    }
}
