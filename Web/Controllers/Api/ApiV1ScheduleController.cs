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

        public ApiV1ScheduleController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager,
            ScheduleManager scheduleManager)
            : base(dbContext, userManager, passwordManager, dbManager)
        {
            _scheduleManager = scheduleManager;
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

            var editUrl = Url.Action("Details", "Queries", new { id = query.QueryID }, Request.Scheme);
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

        private static ScheduleDto ToDto(ScheduledReport schedule) => new(
            ApiConventions.ToApiString(schedule.FrequencyScheduled),
            schedule.Time.HasValue ? schedule.Time.Value.ToString(@"hh\:mm") : null,
            schedule.DayOfWeek.HasValue ? schedule.DayOfWeek.Value.ToString().ToLowerInvariant() : null,
            schedule.DayOfMonth,
            schedule.Recipients);
    }
}
