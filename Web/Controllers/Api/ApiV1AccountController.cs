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
    [Tags("Account")]
    public sealed class ApiV1AccountController : ApiV1Controller
    {
        private readonly SignInManager<ApplicationUser> _signInManager;

        public ApiV1AccountController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager)
            : base(dbContext, userManager)
        {
            _signInManager = signInManager;
        }

        [HttpGet("/api/v1/account")]
        [ProducesResponseType<AccountDto>(StatusCodes.Status200OK)]
        public IActionResult Get()
        {
            var user = Me;
            return Ok(ToDto(user));
        }

        public sealed record AccountUpdateRequest(string FirstName, string LastName);

        [HttpPut("/api/v1/account")]
        [ProducesResponseType<AccountDto>(StatusCodes.Status200OK)]
        public async Task<IActionResult> Update([FromBody] AccountUpdateRequest request)
        {
            var user = Me;

            if (string.IsNullOrWhiteSpace(request.FirstName))
                return Validation("First name is required.", "firstName");
            if (string.IsNullOrWhiteSpace(request.LastName))
                return Validation("Last name is required.", "lastName");

            user.FirstName = request.FirstName.Trim();
            user.LastName = request.LastName.Trim();
            var result = await Users.UpdateAsync(user);
            if (!result.Succeeded)
                return ValidationDetails("Your profile could not be saved.", ApiV1AuthController.IdentityErrors(result));

            return Ok(ToDto(user));
        }

        [HttpPost("/api/v1/account/password")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
        {
            var user = Me;

            if (string.IsNullOrEmpty(request.CurrentPassword))
                return Validation("Enter your current password.", "currentPassword");
            if (string.IsNullOrEmpty(request.NewPassword))
                return Validation("Enter a new password.", "newPassword");

            var result = await Users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded)
            {
                if (result.Errors.Any(e => e.Code == "PasswordMismatch"))
                    return Validation("Your current password is incorrect.", "currentPassword");

                return ValidationDetails("The new password was not accepted.", ApiV1AuthController.IdentityErrors(result, "newPassword"));
            }

            // Keep this browser signed in with a cookie reflecting the new security stamp.
            await _signInManager.RefreshSignInAsync(user);
            return NoContent();
        }

        /// <summary>
        /// Ends every session of the signed-in user, this one included. This browser's cookie is
        /// deleted now; other copies are refused at their next security stamp check (within 5 minutes).
        /// Also cancels the account's unused password-reset and email-confirmation links.
        /// </summary>
        [HttpPost("/api/v1/account/sign-out-everywhere")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public async Task<IActionResult> SignOutEverywhere()
        {
            var result = await Users.UpdateSecurityStampAsync(Me);
            if (!result.Succeeded)
                return ServerError("Your other sessions could not be signed out. Try again.");

            await _signInManager.SignOutAsync();
            return NoContent();
        }

        /// <summary>(Re)sends the email-confirmation link to the signed-in user.</summary>
        [HttpPost("/api/v1/account/confirmation-email")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public async Task<IActionResult> SendConfirmation([FromServices] AccountEmails accountEmails)
        {
            if (Me.EmailConfirmed) return Validation("Your email address is already confirmed.");

            if (!await accountEmails.TrySendConfirmationAsync(Me, Request))
                return ServerError("The confirmation email could not be sent. Check the mail server settings (see docs/mail.md).");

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
