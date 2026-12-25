using System;
using System.Collections.Generic;
using MailKit;
using MailKit.Net.Smtp;
using MimeKit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace QueryTree.Managers
{
    /// <summary>
    /// Sends organisation-invite emails (used by the /api/v1 organisation and connection-users
    /// endpoints through DatabaseAccessManager) so the template logic lives in one place.
    /// </summary>
    public interface IOrganisationInviteManager
    {
        /// <summary>Sends the invitation email. <paramref name="inviteUrl"/> is the link for the invitee.</summary>
        void SendInviteEmail(string fromEmail, string inviteEmail, bool inviteeAlreadyRegistered, string inviteUrl);

        /// <summary>
        /// <see cref="SendInviteEmail"/> for callers that have already saved the invitation:
        /// a mail failure is logged and reported as false rather than thrown.
        /// </summary>
        bool TrySendInviteEmail(string fromEmail, string inviteEmail, bool inviteeAlreadyRegistered, string inviteUrl);
    }

    public sealed class OrganisationInviteManager : IOrganisationInviteManager
    {
        private readonly IEmailSender _emailSender;
        private readonly EmailTemplateRenderer _templates;
        private readonly IConfiguration _config;
        private readonly ILogger<OrganisationInviteManager> _logger;

        public OrganisationInviteManager(
            IEmailSender emailSender,
            EmailTemplateRenderer templates,
            IConfiguration config,
            ILogger<OrganisationInviteManager> logger)
        {
            _emailSender = emailSender;
            _templates = templates;
            _config = config;
            _logger = logger;
        }

        public bool TrySendInviteEmail(string fromEmail, string inviteEmail, bool inviteeAlreadyRegistered, string inviteUrl)
        {
            try
            {
                SendInviteEmail(fromEmail, inviteEmail, inviteeAlreadyRegistered, inviteUrl);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Invitation email to {Email} could not be sent", inviteEmail);
                return false;
            }
        }

        public void SendInviteEmail(string fromEmail, string inviteEmail, bool inviteeAlreadyRegistered, string inviteUrl)
        {
            var email = new MimeMessage();
            email.From.Add(new MailboxAddress("QueryTree", _config.GetValue<string>("Email:SenderAddress")));
            email.To.Add(new MailboxAddress("", inviteEmail));
            email.Subject = string.Format("You have been invited to use QueryTree by {0}", fromEmail);

            var template = inviteeAlreadyRegistered ? "InviteExistingOrganisationUser" : "InviteNewOrganisationUser";
            email.Body = _templates.Render(template, new Dictionary<string, string>
            {
                { "{sender}", fromEmail },
                { "{url}", inviteUrl }
            }).ToMessageBody();

            _emailSender.SendMail(email);
        }
    }
}
