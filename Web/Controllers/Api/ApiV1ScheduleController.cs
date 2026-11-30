using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QueryTree.Enums;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Schedule a query for periodic email delivery (Hangfire-backed).
    /// PUT with frequency "none" removes the schedule.
    /// </summary>
    public sealed class ApiV1ScheduleController : ApiV1Controller
    {
        private readonly ScheduleManager _scheduleManager;
        private readonly IScheduledEmailManager _emailManager;
        private readonly ILogger<ApiV1ScheduleController> _logger;

        public ApiV1ScheduleController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager,
            ScheduleManager scheduleManager,
            IScheduledEmailManager emailManager,
            ILogger<ApiV1ScheduleController> logger)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
            _scheduleManager = scheduleManager;
            _emailManager = emailManager;
            _logger = logger;
        }

        [HttpGet("/api/v1/queries/{id:int}/schedule")]
        public IActionResult Get(int id)
        {
            if (CurrentUser == null) return Unauthorized();

            var query = Db.Queries
                .Include(q => q.ScheduledReport)
                .Include(q => q.DatabaseConnection)
                    .ThenInclude(c => c.Organisation)
                .FirstOrDefault(q => q.QueryID == id);

            if (query?.ScheduledReport == null || UserCanViewDatabase(query.DatabaseConnection) == false)
                return ResourceNotFound();

            return Ok(ToDto(query.ScheduledReport));
        }

        /// <summary>
        /// Sends the scheduled-report email for this query once, right now, to the signed-in
        /// user only — a preview of what recipients will get (report link + Excel attachment).
        /// </summary>
        [HttpPost("/api/v1/queries/{id:int}/schedule/test")]
        public IActionResult SendTest(int id)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var query = Db.Queries
                .Include(q => q.DatabaseConnection)
                    .ThenInclude(c => c.Organisation)
                .FirstOrDefault(q => q.QueryID == id);

            if (query == null || UserCanViewDatabase(query.DatabaseConnection) == false)
                return ResourceNotFound();

            try
            {
                _emailManager.BuildScheduledEmail(query.Name, SpaUrl(SpaLinks.Report(query.QueryID)), user.Email!, query.QueryID);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Test email for query {QueryId} failed", id);
                return new ObjectResult(ApiConventions.Envelope(
                    ApiConventions.Internal,
                    "The test email could not be sent. Check the mail server settings (see docs/mail.md)."))
                {
                    StatusCode = StatusCodes.Status500InternalServerError
                };
            }

            return NoContent();
        }

        [HttpPut("/api/v1/queries/{id:int}/schedule")]
        public IActionResult Put(int id, [FromBody] ScheduleRequest request)
        {
            var user = CurrentUser;
            if (user == null) return Unauthorized();

            var query = Db.Queries
                .Include(q => q.ScheduledReport)
                .Include(q => q.DatabaseConnection)
                    .ThenInclude(c => c.Organisation)
                .FirstOrDefault(q => q.QueryID == id);

            if (query == null || UserCanModifyQuery(query.DatabaseConnection) == false)
                return ResourceNotFound();

            if (ApiConventions.TryParseApiEnum(request.Frequency, out FrequencyScheduled frequency) == false)
            {
                return Validation("frequency must be one of: none, daily, weekly, monthly.", "frequency");
            }

            // Removing the schedule
            if (frequency == FrequencyScheduled.None)
            {
                var existing = Db.ScheduledReports.FirstOrDefault(m => m.ScheduleID == id);
                if (existing != null)
                {
                    Db.ScheduledReports.Remove(existing);
                    Db.SaveChanges();
                }
                _scheduleManager.RemoveJob(id.ToString());
                return NoContent();
            }

            if (ScheduleManager.TryParseTime(request.Time, out var timeOfDay) == false)
            {
                return Validation("time must be a 24-hour time, e.g. \"08:00\".", "time");
            }

            if (frequency == FrequencyScheduled.Monthly &&
                (request.DayOfMonth == null || request.DayOfMonth < 1 || request.DayOfMonth > 31))
            {
                return Validation("dayOfMonth must be between 1 and 31 for monthly schedules.", "dayOfMonth");
            }

            if (frequency == FrequencyScheduled.Weekly && request.DayOfWeek == null)
            {
                return Validation("dayOfWeek is required for weekly schedules.", "dayOfWeek");
            }

            var recipients = ScheduleManager.NormalizeRecipients(request.Recipients, out var recipientError);
            if (recipients == null)
            {
                return Validation(recipientError, "recipients");
            }

            var schedule = Db.ScheduledReports.FirstOrDefault(m => m.ScheduleID == id);

            if (schedule == null)
            {
                schedule = new ScheduledReport
                {
                    Query = query,
                    FrequencyScheduled = frequency,
                    Time = timeOfDay,
                    DayOfWeek = frequency == FrequencyScheduled.Weekly ? ParseDayOfWeek(request.DayOfWeek) : null,
                    DayOfMonth = frequency == FrequencyScheduled.Monthly ? request.DayOfMonth : null,
                    Recipients = recipients
                };
                Db.ScheduledReports.Add(schedule);
            }
            else
            {
                schedule.FrequencyScheduled = frequency;
                schedule.Time = timeOfDay;
                schedule.DayOfWeek = frequency == FrequencyScheduled.Weekly ? ParseDayOfWeek(request.DayOfWeek) : null;
                schedule.DayOfMonth = frequency == FrequencyScheduled.Monthly ? request.DayOfMonth : null;
                schedule.Recipients = recipients;
                Db.Entry(schedule).State = EntityState.Modified;
            }

            Db.SaveChanges();

            var editUrl = SpaUrl(SpaLinks.Report(query.QueryID));
            _scheduleManager.AddOrUpdateJob(schedule, editUrl);

            return Ok(ToDto(schedule));
        }

        private static DayOfWeek ParseDayOfWeek(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) == false && Enum.TryParse<DayOfWeek>(value, ignoreCase: true, out var day))
            {
                return day;
            }
            return DayOfWeek.Monday;
        }

        private ScheduleDto ToDto(ScheduledReport schedule)
        {
            var job = _scheduleManager.GetJobStatus(schedule.ScheduleID.ToString());
            return new ScheduleDto(
                ApiConventions.ToApiString(schedule.FrequencyScheduled),
                schedule.Time.HasValue ? schedule.Time.Value.ToString(@"hh\:mm") : null,
                schedule.DayOfWeek.HasValue ? schedule.DayOfWeek.Value.ToString().ToLowerInvariant() : null,
                schedule.DayOfMonth,
                schedule.Recipients,
                job?.NextRun,
                job?.LastRun,
                job?.LastRunStatus);
        }
    }
}
