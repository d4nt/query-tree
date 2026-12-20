using Microsoft.AspNetCore.Http;
using System.Linq;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Invitations addressed to the current user: list, and accept / decline
    /// (organisation invitations and pending database invitations). The rules are in
    /// <see cref="InvitationManager"/>.
    /// </summary>
    [Tags("Invitations")]
    public sealed class ApiV1InvitationsController : ApiV1Controller
    {
        private readonly InvitationManager _invitations;

        public ApiV1InvitationsController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            InvitationManager invitations)
            : base(dbContext, userManager)
        {
            _invitations = invitations;
        }

        [HttpGet("/api/v1/invitations")]
        [ProducesResponseType<MyInvitationsDto>(StatusCodes.Status200OK)]
        public IActionResult Mine()
        {
            var organisations = _invitations.PendingOrganisationInvites(Me)
                .Select(i => new OrganisationInvitationDto(i.InviteId, i.OrganisationName, i.InvitedBy))
                .ToList();

            var databases = _invitations.PendingDatabaseInvites(Me)
                .Select(uc => new DatabaseInvitationDto(
                    uc.DatabaseConnectionID,
                    uc.DatabaseConnection?.Name ?? string.Empty,
                    ApiAccess.ToApi(uc.Type)))
                .ToList();

            return Ok(new MyInvitationsDto(organisations, databases));
        }

        /// <summary>
        /// Accept an invitation to join another organisation. If the caller is the only member
        /// of their current organisation, its databases move with them; otherwise they leave
        /// those databases behind. Other pending organisation invitations are declined.
        /// </summary>
        [HttpPost("/api/v1/invitations/organisations/{id:int}/accept")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public IActionResult AcceptOrganisation(int id) =>
            _invitations.AcceptOrganisationInvite(Me, id) ? NoContent() : ResourceNotFound();

        [HttpPost("/api/v1/invitations/organisations/{id:int}/decline")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public IActionResult DeclineOrganisation(int id) =>
            _invitations.DeclineOrganisationInvite(Me, id) ? NoContent() : ResourceNotFound();

        /// <summary>Take up a pending database invitation addressed to the caller's email.</summary>
        [HttpPost("/api/v1/invitations/databases/{databaseId:int}/accept")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public IActionResult AcceptDatabase(int databaseId) =>
            _invitations.AcceptDatabaseInvite(Me, databaseId) ? NoContent() : ResourceNotFound();

        [HttpPost("/api/v1/invitations/databases/{databaseId:int}/decline")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public IActionResult DeclineDatabase(int databaseId) =>
            _invitations.DeclineDatabaseInvite(Me, databaseId) ? NoContent() : ResourceNotFound();
    }
}
