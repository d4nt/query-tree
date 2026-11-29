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
    /// Invitations addressed to the current user.
    /// Accepting/rejecting organisation invitations involves a registration-style
    /// state transition and is intentionally left to the existing MVC flow
    /// (/Invitations) in this phase; this endpoint lets the SPA surface them.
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
                    uc.Type.ToString()))
                .ToList();

            return Ok(new MyInvitationsDto(organisations, databases));
        }
    }
}
