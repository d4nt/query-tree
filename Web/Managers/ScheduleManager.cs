using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Hangfire;
using QueryTree.Enums;
using QueryTree.Models;

namespace QueryTree.Managers
{
    /// <summary>
    /// Hangfire job management for scheduled reports, used by the /api/v1 schedule endpoints.
    /// Keeps the cron-building and validation logic in one place.
    /// </summary>
    public sealed class ScheduleManager
    {
        private readonly IScheduledEmailManager _emailManager;
        private readonly IRecurringJobManager _recurringJobs;
        private readonly JobStorage? _storage;

        public ScheduleManager(IScheduledEmailManager emailManager, IRecurringJobManager recurringJobs, JobStorage? storage = null)
        {
            _emailManager = emailManager;
            _recurringJobs = recurringJobs;
            _storage = storage;
        }

        /// <summary>Execution history of a schedule's recurring job, as Hangfire recorded it.</summary>
        public sealed record JobStatus(DateTime? NextRun, DateTime? LastRun, string? LastRunStatus);

        /// <summary>
        /// Next / last execution of the schedule's recurring job. Returns null when job storage
        /// isn't available or the job doesn't exist; this is informational, never fatal.
        /// </summary>
        public JobStatus? GetJobStatus(string scheduleId)
        {
            if (_storage == null) return null;
            try
            {
                using var connection = _storage.GetConnection();
                var job = Hangfire.Storage.StorageConnectionExtensions
                    .GetRecurringJobs(connection, new[] { scheduleId })
                    .FirstOrDefault(j => !j.Removed);
                if (job == null) return null;
                return new JobStatus(
                    job.NextExecution.HasValue ? DateTime.SpecifyKind(job.NextExecution.Value, DateTimeKind.Utc) : null,
                    job.LastExecution.HasValue ? DateTime.SpecifyKind(job.LastExecution.Value, DateTimeKind.Utc) : null,
                    job.LastJobState);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Schedules run in UTC (stated in the dialog and docs), whatever the server's own zone.</summary>
        public static readonly TimeZoneInfo ScheduleTimeZone = TimeZoneInfo.Utc;

        /// <summary>Adds or updates the recurring job for a saved schedule.</summary>
        public void AddOrUpdateJob(ScheduledReport schedule, string editUrl)
        {
            if (schedule.FrequencyScheduled == FrequencyScheduled.Daily)
            {
                AddOrUpdateJob(schedule, editUrl, $"{schedule.Time.Value.Minutes} {schedule.Time.Value.Hours} * * *");
            }
            else if (schedule.FrequencyScheduled == FrequencyScheduled.Weekly)
            {
                AddOrUpdateJob(schedule, editUrl, $"{schedule.Time.Value.Minutes} {schedule.Time.Value.Hours} * * {(int)schedule.DayOfWeek}");
            }
            else if (schedule.FrequencyScheduled == FrequencyScheduled.Monthly)
            {
                AddOrUpdateJob(schedule, editUrl, $"{schedule.Time.Value.Minutes} {schedule.Time.Value.Hours} {schedule.DayOfMonth} * *");
            }
        }

        private void AddOrUpdateJob(ScheduledReport schedule, string editUrl, string period)
        {
            // Service-based Hangfire API (works whether or not the Hangfire server runs in-process),
            // as opposed to the static RecurringJob class which requires JobStorage.Current to be set.
            _recurringJobs.AddOrUpdate(
                schedule.ScheduleID.ToString(),
                Hangfire.Common.Job.FromExpression(() => _emailManager.BuildScheduledEmail(schedule.Query.Name, editUrl, schedule.Recipients, schedule.Query.QueryID)),
                period,
                new RecurringJobOptions { TimeZone = ScheduleTimeZone });
        }

        /// <summary>Removes the recurring job for a schedule, if any.</summary>
        public void RemoveJob(string scheduleId)
        {
            _recurringJobs.RemoveIfExists(scheduleId);
        }

        /// <summary>
        /// Accepts 24-hour "HH:mm" (API convention) as well as the older 12-hour "h:mm tt" form.
        /// </summary>
        public static bool TryParseTime(string? value, out TimeSpan timeOfDay)
        {
            timeOfDay = default;
            if (string.IsNullOrWhiteSpace(value)) return false;

            if (DateTime.TryParseExact(value.Trim(), new[] { "HH:mm", "h:mm tt" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                timeOfDay = parsed.TimeOfDay;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Validates a comma-separated recipient list. Returns a normalized string, or null
        /// along with a human-readable reason in <paramref name="error"/>.
        /// </summary>
        public static string? NormalizeRecipients(string? recipients, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(recipients))
            {
                error = "recipients is required.";
                return null;
            }

            // Trim around each address (don't strip spaces inside one: "a b@x.com" is invalid).
            var emails = recipients.Split(',').Select(e => e.Trim()).Where(e => e.Length > 0).ToArray();
            if (emails.Length == 0)
            {
                error = "recipients is required.";
                return null;
            }

            foreach (var email in emails)
            {
                if (!Emails.IsValid(email))
                {
                    error = "recipients must be comma-separated email addresses.";
                    return null;
                }
            }

            return string.Join(", ", emails);
        }
    }
}
