using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.AspNetCore.Hosting;
using QueryTree.Models;

using MimeKit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using QueryTree.Services;

namespace QueryTree.Managers
{
    public interface IScheduledEmailManager
    {
        /// <summary>
        /// The scheduled job (Hangfire stores calls to this signature: don't change it). Skips the
        /// email if this query's report was emailed in the last minute, which happens when several
        /// Hangfire workers pick up the same job. A report that fails to run sends nothing: the
        /// failure is logged and thrown (<see cref="ReportRunException"/>) so Hangfire records the
        /// run as failed. A database failure is retried as usual; a saved definition that can't be
        /// run (<see cref="ReportDefinitionException"/>) is not, since it would fail the same way.
        /// </summary>
        [Hangfire.AutomaticRetry(ExceptOn = new[] { typeof(ReportDefinitionException) })]
        void BuildScheduledEmail(string queryName, string editUrl, string recipients, int queryId);

        /// <summary>
        /// The same email sent once, now (the schedule dialog's test email). Throws
        /// <see cref="ReportRunException"/>, sending nothing, when the report fails to run.
        /// </summary>
        void SendTestEmail(string queryName, string editUrl, string recipient, int queryId);
    }


    public class ScheduledEmailManager : IScheduledEmailManager
    {
		private readonly IEmailSenderService _emailSenderService;
		private readonly IEmailSender _emailSender;
		private readonly IConfiguration _config;
		private readonly ApplicationDbContext _db;
		private readonly DbManager _dbMgr;
		private readonly IWebHostEnvironment _env;
		private readonly ConvertManager _convertManager;
		private readonly ILogger<ScheduledEmailManager> _logger;


		public ScheduledEmailManager(
			IEmailSenderService emailSenderService,
			IEmailSender emailSender,
			IConfiguration config,
			ApplicationDbContext db,
			IWebHostEnvironment env,
			DbManager dbManager,
			ILogger<ScheduledEmailManager> logger)
		{
			_emailSenderService = emailSenderService;
			_emailSender = emailSender;
			_config = config;
			_db = db;
			_env = env;
			_dbMgr = dbManager;
			_logger = logger;
			_convertManager = new ConvertManager();
		}

		// Hangfire reads filters from the runtime type's method (ScheduleManager stores the job from
		// the concrete instance), so the exemption is declared here as well as on the interface.
		[Hangfire.AutomaticRetry(ExceptOn = new[] { typeof(ReportDefinitionException) })]
		public void BuildScheduledEmail(string queryName, string editUrl, string recipients, int queryId)
		{
			if (string.IsNullOrEmpty(recipients))
			{
				return;
			}

			if(!_emailSenderService.TrySetDelivered(queryId)) 
			{
				return;
			}

			try
			{
				SendReportEmail(queryName, editUrl, recipients, queryId);
			}
			catch (ReportRunException ex)
			{
				_logger.LogError("Scheduled report {QueryId} ({QueryName}) was not emailed: the report failed to run: {Error}",
					queryId, queryName, ex.Message);
				_emailSenderService.ClearDelivered(queryId);
				throw;
			}
			catch
			{
				// A failed send must not suppress Hangfire's retry (it falls inside the window).
				_emailSenderService.ClearDelivered(queryId);
				throw;
			}
		}

		public void SendTestEmail(string queryName, string editUrl, string recipient, int queryId)
		{
			if (string.IsNullOrEmpty(recipient))
			{
				return;
			}

			SendReportEmail(queryName, editUrl, recipient, queryId);
		}

		private void SendReportEmail(string queryName, string editUrl, string recipients, int queryId)
		{
			var query = _db.Queries
                .Include(q => q.DatabaseConnection)
                .FirstOrDefault(q => q.QueryID == queryId);
                
            if (query != null)
            {
                // Checked, upgraded and run exactly as the results endpoint does.
                var data = _dbMgr.GetSavedQueryData(query, null, null);
                if (data.Status != "ok")
                {
                    // Never email an empty spreadsheet in place of the report.
                    throw data.DefinitionRejected ? new ReportDefinitionException(data) : new ReportRunException(data);
                }

                var attachment = _convertManager.ToExcel(data);

                var message = new MimeKit.MimeMessage();

                foreach (var email in recipients.Split(','))
                    message.To.Add(new MailboxAddress("", email));

                message.From.Add(new MailboxAddress("QueryTree", _config.GetValue<string>("Email:SenderAddress")));
                message.Subject = string.Format("Here's your scheduled report {0}", queryName);

                // load template
                string text = System.IO.File.ReadAllText(Path.Combine(_env.WebRootPath, @"../EmailTemplates/ScheduledReport.txt"));
                string html = System.IO.File.ReadAllText(Path.Combine(_env.WebRootPath, @"../EmailTemplates/ScheduledReport.html"));

                // set up replacements
                var replacements = new Dictionary<string, string>
                {
                    { "{reportname}", queryName },
                    // Schedules saved by the legacy UI still carry its report link.
                    { "{editurl}", QueryTree.Api.SpaLinks.UpgradeLegacyLink(editUrl) }
                };

                // do replacement
                foreach (var key in replacements.Keys)
                {
                    text = text.Replace(key, replacements[key]);
                    html = html.Replace(key, replacements[key]);
                }

                var builder = new BodyBuilder();

                builder.TextBody = text;
                builder.HtmlBody = html;

                using (var stream = new MemoryStream(attachment))
                {
                    var fileName = queryName == null || queryName.Length == 0 ? "report" : queryName;
                    builder.Attachments.Add(string.Format("{0}.xlsx", fileName), stream);
                }

                message.Body = builder.ToMessageBody();

                _emailSender.SendMail(message);
            }
		}
    }
}