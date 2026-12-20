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
    /// A connection's Users tab: who can see this database and with which role.
    /// Members of the owning organisation have implicit full access and are listed
    /// read-only; everyone else has an explicit admin / reportBuilder / reportViewer row,
    /// which may still be a pending invitation for an unregistered email address.
    /// </summary>
    [Tags("Connection access")]
    public sealed class ApiV1ConnectionUsersController : ApiV1Controller
    {
        private readonly IOrganisationInviteManager _inviteManager;
        private readonly DatabaseAccessManager _accessManager;

        public ApiV1ConnectionUsersController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IOrganisationInviteManager inviteManager,
            DatabaseAccessManager accessManager)
            : base(dbContext, userManager)
        {
            _inviteManager = inviteManager;
            _accessManager = accessManager;
        }

        [HttpGet("/api/v1/connections/{id:int}/users")]
        [ProducesResponseType<List<ConnectionUserDto>>(StatusCodes.Status200OK)]
        public IActionResult List(int id)
        {
            var connection = LoadConnection(id, DatabaseAccess.Admin);
            if (connection == null) return ResourceNotFound();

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
        [ProducesResponseType<EmailSentDto>(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public IActionResult Upsert(int id, [FromBody] ConnectionUserRequest request)
        {
            var user = Me;

            var connection = LoadConnection(id, DatabaseAccess.Admin);
            if (connection == null) return ResourceNotFound();

            if (!Emails.IsValid(request.Email))
                return Validation("Enter a valid email address.", "email");
            if (!ApiAccess.TryParse(request.AccessType, out var accessType))
                return Validation("accessType must be one of: admin, reportBuilder, reportViewer.", "accessType");

            var email = Emails.Normalize(request.Email);
            var change = _accessManager.GrantDatabaseAccess(user, connection, email, accessType);
            if (change.Error != null) return Validation(change.Error, change.ErrorField);

            // A change of role needs no email; new access gets an invitation (access is
            // granted either way, and the client says if the email didn't go out).
            if (!change.Created) return NoContent();

            bool registered = change.Account != null;
            var url = SpaUrl(registered ? SpaLinks.Connection(id) : SpaLinks.Register(email));
            bool emailSent = _inviteManager.TrySendInviteEmail(user.Email!, email, registered, url);
            return Ok(new EmailSentDto(emailSent));
        }

        [HttpDelete("/api/v1/connections/{id:int}/users/{email}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public IActionResult Remove(int id, string email)
        {
            var connection = LoadConnection(id, DatabaseAccess.Admin);
            if (connection == null) return ResourceNotFound();

            if (!_accessManager.RevokeDatabaseAccess(id, email ?? string.Empty)) return ResourceNotFound();
            return NoContent();
        }

        private static string? DisplayName(ApplicationUser u)
        {
            var name = $"{u.FirstName} {u.LastName}".Trim();
            return name.Length == 0 ? null : name;
        }
    }
}
