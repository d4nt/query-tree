using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>The signed-in user's own profile and credentials (SPA "Profile &amp; security").</summary>
    public sealed class ApiV1AccountController : ApiV1Controller
    {
        private readonly SignInManager<ApplicationUser> _signInManager;

        public ApiV1AccountController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            IPasswordManager passwordManager,
            DbManager dbManager)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
            _signInManager = signInManager;
        }

        [HttpGet("/api/v1/account")]
        public IActionResult Get()
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();
            return Ok(ToDto(user));
        }

        public sealed record AccountUpdateRequest(string FirstName, string LastName);

        [HttpPut("/api/v1/account")]
        public async Task<IActionResult> Update([FromBody] AccountUpdateRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            if (string.IsNullOrWhiteSpace(request.FirstName))
                return Validation("First name is required.", "firstName");
            if (string.IsNullOrWhiteSpace(request.LastName))
                return Validation("Last name is required.", "lastName");

            user.FirstName = request.FirstName.Trim();
            user.LastName = request.LastName.Trim();
            await Users.UpdateAsync(user);

            return Ok(ToDto(user));
        }

        [HttpPost("/api/v1/account/password")]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            if (string.IsNullOrEmpty(request.CurrentPassword))
                return Validation("Enter your current password.", "currentPassword");
            if (string.IsNullOrEmpty(request.NewPassword))
                return Validation("Enter a new password.", "newPassword");

            var result = await Users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded)
            {
                if (result.Errors.Any(e => e.Code == "PasswordMismatch"))
                    return Validation("Your current password is incorrect.", "currentPassword");

                return new ObjectResult(ApiConventions.Envelope(
                    ApiConventions.Validation,
                    "The new password was not accepted.",
                    ApiV1AuthController.IdentityErrors(result, "newPassword")))
                {
                    StatusCode = StatusCodes.Status400BadRequest
                };
            }

            // Keep this browser signed in with a cookie reflecting the new security stamp.
            await _signInManager.RefreshSignInAsync(user);
            return NoContent();
        }

        /// <summary>(Re)sends the email-confirmation link to the signed-in user.</summary>
        [HttpPost("/api/v1/account/confirmation-email")]
        public async Task<IActionResult> SendConfirmation([FromServices] QueryTree.IEmailSender emailSender)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();
            if (user.EmailConfirmed) return Validation("Your email address is already confirmed.");

            try
            {
                var code = await Users.GenerateEmailConfirmationTokenAsync(user);
                var link = SpaUrl(SpaLinks.ConfirmEmail(user.Id, code));
                emailSender.SendMail(user.Email, "Confirm your email",
                    "Please confirm your QueryTree account by clicking <a href=\"" + link + "\">here</a>.");
            }
            catch (Exception)
            {
                return new ObjectResult(ApiConventions.Envelope(ApiConventions.Internal,
                    "The confirmation email could not be sent. Check the mail server settings (see docs/mail.md)."))
                {
                    StatusCode = StatusCodes.Status500InternalServerError
                };
            }

            return NoContent();
        }

        private AccountDto ToDto(ApplicationUser user)
        {
            var otherDatabases = Db.UserDatabaseConnections
                .Include(uc => uc.DatabaseConnection)
                .Where(uc => uc.ApplicationUserID == user.Id && uc.DatabaseConnection.OrganisationId != user.OrganisationId)
                .ToList()
                .Select(uc => new AccountDatabaseAccessDto(
                    uc.DatabaseConnectionID,
                    uc.DatabaseConnection.Name,
                    ApiAccess.ToApi(uc.Type)))
                .OrderBy(d => d.DatabaseName)
                .ToList();

            return new AccountDto(
                user.Id,
                user.FirstName ?? string.Empty,
                user.LastName ?? string.Empty,
                user.Email ?? string.Empty,
                user.EmailConfirmed,
                user.CreatedOn,
                new OrganisationDto(user.OrganisationId, user.Organisation?.OrganisationName ?? string.Empty),
                otherDatabases);
        }
    }
}
