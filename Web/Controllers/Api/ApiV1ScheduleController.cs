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
    [Tags("Schedules")]
    public sealed class ApiV1ScheduleController : ApiV1Controller
    {
        private readonly ScheduleManager _scheduleManager;
        private readonly IScheduledEmailManager _emailManager;
        private readonly ILogger<ApiV1ScheduleController> _logger;

        public ApiV1ScheduleController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            ScheduleManager scheduleManager,
            IScheduledEmailManager emailManager,
            ILogger<ApiV1ScheduleController> logger)
            : base(dbContext, userManager)
        {
            _scheduleManager = scheduleManager;
            _emailManager = emailManager;
            _logger = logger;
        }

        [HttpGet("/api/v1/queries/{id:int}/schedule")]
        [ProducesResponseType<ScheduleDto>(StatusCodes.Status200OK)]
        public IActionResult Get(int id)
        {
            var query = LoadQuery(id, DatabaseAccess.View);
            if (query?.ScheduledReport == null) return ResourceNotFound();

            return Ok(ToDto(query.ScheduledReport));
        }

        /// <summary>
        /// Sends the scheduled-report email for this query once, right now, to the signed-in
        /// user only — a preview of what recipients will get (report link + Excel attachment).
        /// A report that fails to run sends nothing and answers like <c>results</c>:
        /// 422 <c>invalid_definition</c> or 502 <c>upstream_error</c>.
        /// </summary>
        [HttpPost("/api/v1/queries/{id:int}/schedule/test")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ApiErrors(StatusCodes.Status422UnprocessableEntity, StatusCodes.Status502BadGateway)]
        public IActionResult SendTest(int id)
        {
            var query = LoadQuery(id, DatabaseAccess.View);
            if (query == null) return ResourceNotFound();

            try
            {
                _emailManager.SendTestEmail(query.Name, SpaUrl(SpaLinks.Report(query.QueryID)), Me.Email!, query.QueryID);
            }
            catch (ReportRunException ex)
            {
                // The report itself failed (nothing was sent): answer as `results` would.
                return ReportFailure(ex.Response)!;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Test email for query {QueryId} failed", id);
                return ServerError("The test email could not be sent. Check the mail server settings (see docs/mail.md).");
            }

            return NoContent();
        }

        [HttpPut("/api/v1/queries/{id:int}/schedule")]
        [ProducesResponseType<ScheduleDto>(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public IActionResult Put(int id, [FromBody] ScheduleRequest request)
        {
            var query = LoadQuery(id, DatabaseAccess.BuildReports);
            if (query == null) return ResourceNotFound();

            if (ApiConventions.TryParseApiEnum(request.Frequency, out FrequencyScheduled frequency) == false)
            {
                return Validation("frequency must be one of: none, daily, weekly, monthly.", "frequency");
            }

            // Removing the schedule
            if (frequency == FrequencyScheduled.None)
            {
                if (query.ScheduledReport != null)
                {
                    Db.ScheduledReports.Remove(query.ScheduledReport);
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

            var schedule = query.ScheduledReport;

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
            }

            Db.SaveChanges();

            var editUrl = SpaUrl(SpaLinks.Report(query.QueryID));
            _scheduleManager.AddOrUpdateJob(schedule, editUrl);

            return Ok(ToDto(schedule));
        }

        private static DayOfWeek ParseDayOfWeek(string? value)
        {
            if (ApiConventions.TryParseApiEnum<DayOfWeek>(value, out var day))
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
