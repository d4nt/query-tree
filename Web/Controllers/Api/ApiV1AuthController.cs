using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using QueryTree.Managers;
using QueryTree.Models;
using QueryTree.Services;

namespace QueryTree.Api
{
    /// <summary>
    /// JSON sign-in flows for the SPA: login, logout, register, forgot / reset password,
    /// email confirmation. Same Identity behaviour as the MVC AccountController, but with
    /// the API error envelope instead of re-rendered Razor forms.
    ///
    /// Anti-forgery applies to these POSTs too: anonymous callers fetch a token from
    /// GET /api/v1/antiforgery first, and must fetch a fresh one after signing in.
    /// </summary>
    public sealed class ApiV1AuthController : ApiV1Controller
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IEmailSender _emailSender;
        private readonly ILogger<ApiV1AuthController> _logger;

        public ApiV1AuthController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            IPasswordManager passwordManager,
            DbManager dbManager,
            IEmailSender emailSender,
            ILogger<ApiV1AuthController> logger)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
            _signInManager = signInManager;
            _emailSender = emailSender;
            _logger = logger;
        }

        [HttpPost("/api/v1/auth/login")]
        [AllowAnonymous]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
                return Validation("Enter your email address and password.");

            var result = await _signInManager.PasswordSignInAsync(
                request.Email.Trim(), request.Password, request.RememberMe, lockoutOnFailure: false);

            if (result.IsLockedOut)
            {
                _logger.LogWarning("Locked-out account attempted to sign in.");
                return Validation("This account is temporarily locked. Try again later or reset your password.");
            }

            if (!result.Succeeded)
                return Validation("Invalid email address or password.");

            return NoContent();
        }

        [HttpPost("/api/v1/auth/logout")]
        [AllowAnonymous]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            return NoContent();
        }

        [HttpPost("/api/v1/auth/register")]
        [AllowAnonymous]
        public async Task<IActionResult> Register([FromBody] RegisterRequest request)
        {
            var details = new Dictionary<string, string[]>();
            void Require(string? value, string field, string label)
            {
                if (string.IsNullOrWhiteSpace(value)) details[field] = new[] { $"{label} is required." };
            }
            Require(request.FirstName, "firstName", "First name");
            Require(request.LastName, "lastName", "Last name");
            Require(request.OrganisationName, "organisationName", "Organisation name");
            Require(request.Email, "email", "Email");
            Require(request.Password, "password", "Password");
            if (!details.ContainsKey("email") && !IsEmail(request.Email))
                details["email"] = new[] { "Enter a valid email address." };
            if (details.Count > 0)
                return ValidationDetails("Please fix the highlighted fields.", details);

            var email = request.Email.Trim();
            var user = new ApplicationUser
            {
                FirstName = request.FirstName.Trim(),
                LastName = request.LastName.Trim(),
                UserName = email,
                Email = email,
                CreatedOn = DateTime.Now
            };
            var org = new Organisation { OrganisationName = request.OrganisationName.Trim(), CreatedOn = DateTime.Now };
            Db.Add(org);
            user.Organisation = org;

            var result = await Users.CreateAsync(user, request.Password);
            if (!result.Succeeded)
            {
                // Don't keep an orphaned organisation around.
                Db.Entry(org).State = Microsoft.EntityFrameworkCore.EntityState.Detached;
                return ValidationDetails("Your account could not be created.", IdentityErrors(result));
            }

            // Database invitations sent to this address before they registered now belong to them.
            string lowerEmail = Emails.Normalize(email);
            foreach (var invitation in Db.UserDatabaseConnections.Where(u => u.ApplicationUserID == null && u.InviteEmail != null && u.InviteEmail.ToLower() == lowerEmail))
            {
                invitation.InviteEmail = null;
                invitation.ApplicationUserID = user.Id;
            }
            Db.SaveChanges();

            await _signInManager.SignInAsync(user, isPersistent: false);

            // Confirmation is informational (sign-in doesn't require it), so a mail failure
            // must not fail the registration.
            await TrySendConfirmationAsync(user);
            return NoContent();
        }

        /// <summary>Always 204 — never reveals whether an account exists.</summary>
        [HttpPost("/api/v1/auth/forgot-password")]
        [AllowAnonymous]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Email) || !IsEmail(request.Email))
                return Validation("Enter a valid email address.", "email");

            var user = await Users.FindByEmailAsync(request.Email.Trim());
            if (user != null)
            {
                var code = await Users.GeneratePasswordResetTokenAsync(user);
                var link = SpaUrl(SpaLinks.ResetPassword(user.Email!, code));
                _emailSender.SendMail(user.Email, "Reset Password",
                    "Please reset your password by clicking <a href=\"" + link + "\">here</a>. " +
                    "If you did not request this password reset, you can safely ignore it - nothing has been changed.");
            }

            return NoContent();
        }

        [HttpPost("/api/v1/auth/reset-password")]
        [AllowAnonymous]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code) || string.IsNullOrEmpty(request.Password))
                return Validation("Email, reset code and new password are required.");

            var user = await Users.FindByEmailAsync(request.Email.Trim());
            if (user == null)
                return Validation("This reset link is invalid or has expired.");

            var result = await Users.ResetPasswordAsync(user, request.Code, request.Password);
            if (!result.Succeeded)
            {
                if (result.Errors.Any(e => e.Code == "InvalidToken"))
                    return Validation("This reset link is invalid or has expired.");
                return ValidationDetails("The new password was not accepted.", IdentityErrors(result));
            }

            return NoContent();
        }

        [HttpPost("/api/v1/auth/confirm-email")]
        [AllowAnonymous]
        public async Task<IActionResult> ConfirmEmail([FromBody] ConfirmEmailRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.UserId) || string.IsNullOrWhiteSpace(request.Code))
                return Validation("This confirmation link is incomplete.");

            var user = await Users.FindByIdAsync(request.UserId);
            if (user == null)
                return Validation("This confirmation link is invalid or has expired.");

            var result = await Users.ConfirmEmailAsync(user, request.Code);
            if (!result.Succeeded)
                return Validation("This confirmation link is invalid or has expired.");

            return NoContent();
        }

        // --------------------------------------------------------------------- helpers

        internal async Task<bool> TrySendConfirmationAsync(ApplicationUser user)
        {
            try
            {
                var code = await Users.GenerateEmailConfirmationTokenAsync(user);
                var link = SpaUrl(SpaLinks.ConfirmEmail(user.Id, code));
                _emailSender.SendMail(user.Email, "Confirm your email",
                    "Please confirm your QueryTree account by clicking <a href=\"" + link + "\">here</a>.");
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not send the email confirmation message.");
                return false;
            }
        }

        private ObjectResult ValidationDetails(string message, Dictionary<string, string[]> details)
            => new(ApiConventions.Envelope(ApiConventions.Validation, message, details))
            {
                StatusCode = StatusCodes.Status400BadRequest
            };

        /// <summary>Maps Identity errors onto the request fields they concern.</summary>
        internal static Dictionary<string, string[]> IdentityErrors(IdentityResult result, string passwordField = "password")
        {
            return result.Errors
                .GroupBy(e =>
                    e.Code.StartsWith("Password", StringComparison.Ordinal) ? passwordField :
                    e.Code.Contains("Email", StringComparison.Ordinal) || e.Code.Contains("UserName", StringComparison.Ordinal) ? "email" :
                    "general")
                .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray());
        }

        internal static bool IsEmail(string? value) =>
            value != null && Regex.IsMatch(value.Trim(), @"^[^\s@]+@[^\s@]+\.[^\s@]+$");
    }
}
