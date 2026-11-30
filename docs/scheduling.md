# Scheduling reports

Any saved report can be emailed to a list of people on a schedule. Each email has the report's
name and a link to open it in QueryTree, with the full results attached as an Excel file.

## Setting up a schedule

Open the report and click **Schedule & email**.

![The schedule and email dialog](images/schedule.png)

- **Frequency**: daily, weekly (choose the day of the week) or monthly (choose the day of the
  month). A monthly schedule on the 29th–31st skips months that don't have that day.
- **Time**: 24-hour clock. Times are in **UTC**, whatever the dialog's "server time" label says
  (the scheduler's default time zone), so 08:00 means 08:00 UTC.
- **Recipients**: one or more email addresses, separated by commas or new lines. Recipients don't
  need a QueryTree account. They get the results as an attachment, and the link only works for
  people who can sign in and see the database.
- **Send test email to me** sends the report to your own address straight away, to check that
  mail is working and the report looks right.

**Save schedule** puts it into effect straight away. The report's page and the database's report
list then show it as **Scheduled**. To change a schedule, open the dialog again. To stop it,
click **Remove schedule**. Deleting a report also deletes its schedule.

You need the Builder or Admin role on the database to create or change a schedule. Viewers can
see it (see [Sharing](sharing.md)).

## What the server needs

Scheduled emails need two things in the configuration (`Web/appsettings.json`, a
`Web/usersettings.json` override, or environment variables):

1. **A mail server**: the `Email` section. See [Configuring email](mail.md).
2. **The background job server**: set `RunHangfire` to `true`:

   ```json
   {
     "RunHangfire": "true"
   }
   ```

   or, as an environment variable, `RunHangfire=true`. Without it, schedules are saved but no
   emails are sent. The test email doesn't need it, because it's sent straight away.

Schedules are stored as [Hangfire](https://www.hangfire.io/) recurring jobs in QueryTree's own
database (SQLite or SQL Server). If several instances share a SQL Server data store, you can turn
`RunHangfire` on for one of them or for all of them: Hangfire runs each job only once.
