using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using QueryTree.Api;
using QueryTree.Models;

namespace QueryTree.Managers
{
    /// <summary>
    /// The emails about a user's own account (confirm your address, reset your password):
    /// the Identity token, the SPA link and the message text in one place. Links are built
    /// against the request passed to each method so they carry the host and any sub-folder.
    /// </summary>
    public class AccountEmails
    {
        private readonly UserManager<ApplicationUser> _users;
        private readonly IEmailSender _emailSender;
        private readonly ILogger<AccountEmails> _logger;

        public AccountEmails(UserManager<ApplicationUser> users, IEmailSender emailSender, ILogger<AccountEmails> logger)
        {
            _users = users;
            _emailSender = emailSender;
            _logger = logger;
        }

        /// <summary>Sends the email-confirmation link. Returns false (and logs) when it could not be sent.</summary>
        public async Task<bool> TrySendConfirmationAsync(ApplicationUser user, HttpRequest request)
        {
            try
            {
                var code = await _users.GenerateEmailConfirmationTokenAsync(user);
                var link = SpaLinks.Absolute(request, SpaLinks.ConfirmEmail(user.Id, code));
                _emailSender.SendMail(user.Email, "Confirm your email",
                    "Please confirm your QueryTree account by clicking <a href=\"" + link + "\">here</a>.");
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "The email confirmation message could not be sent.");
                return false;
            }
        }

        /// <summary>
        /// Sends the password-reset link. Returns false (and logs) when it could not be sent; callers
        /// must not tell the requester, or a mail outage would reveal which addresses have accounts.
        /// </summary>
        public async Task<bool> TrySendPasswordResetAsync(ApplicationUser user, HttpRequest request)
        {
            try
            {
                var code = await _users.GeneratePasswordResetTokenAsync(user);
                var link = SpaLinks.Absolute(request, SpaLinks.ResetPassword(user.Email!, code));
                _emailSender.SendMail(user.Email, "Reset Password",
                    "Please reset your password by clicking <a href=\"" + link + "\">here</a>. " +
                    "If you did not request this password reset, you can safely ignore it - nothing has been changed.");
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "The password reset message could not be sent.");
                return false;
            }
        }
    }
}
