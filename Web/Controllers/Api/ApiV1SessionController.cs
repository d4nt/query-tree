using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>Session + anti-forgery token endpoints for the SPA.</summary>
    public sealed class ApiV1SessionController : ApiV1Controller
    {
        public ApiV1SessionController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
        }

        /// <summary>Current user + organisation, or 401 when signed out.</summary>
        [HttpGet("/api/v1/session")]
        public IActionResult Session()
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            return Ok(new SessionDto(
                new SessionUserDto(user.Id, user.FirstName ?? string.Empty, user.LastName ?? string.Empty, user.Email ?? string.Empty),
                user.Organisation != null
                    ? new OrganisationDto(user.Organisation.OrganisationId, user.Organisation.OrganisationName)
                    : new OrganisationDto(user.OrganisationId, null!)));
        }

        /// <summary>
        /// Primes the anti-forgery token for SPA mutation requests:
        /// stores the XSRF-TOKEN cookie and returns the token; the client then
        /// sends it back in the X-XSRF-TOKEN header on POST/PUT/DELETE calls.
        /// </summary>
        [HttpGet("/api/v1/antiforgery")]
        [AllowAnonymous]
        public IActionResult Antiforgery(IAntiforgery antiforgery)
        {
            var tokens = antiforgery.GetAndStoreTokens(HttpContext);
            return Ok(new { token = tokens.RequestToken });
        }
    }
}
