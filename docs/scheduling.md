# Scheduling reports

Any saved report can be emailed to a list of people on a schedule. Each email has the report's
name and a link to open it in QueryTree, with the full results attached as an Excel file.

## Setting up a schedule

Open the report and click **Schedule & email**.

![The schedule and email dialog](images/schedule.png)

- **Frequency**: daily, weekly (choose the day of the week) or monthly (choose the day of the
  month). A monthly schedule on the 29th–31st skips months that don't have that day.
- **Time**: 24-hour clock. Times are always in **UTC**, whatever time zone the server is in
  (the dialog says so, and so do the "next send" and "last sent" times), so 08:00 means 08:00 UTC.
- **Recipients**: one or more email addresses, separated by commas or new lines. Recipients don't
  need a QueryTree account. They get the results as an attachment, and the link only works for
  people who can sign in and see the database.
- **Send test email to me** sends the report to your own address straight away, to check that
  mail is working and the report looks right. If the report can't run (the database can't be
  reached, or the report needs fixing in the builder), no email is sent and the dialog shows the
  error instead.

If a scheduled report fails to run, nobody is emailed: QueryTree never sends an empty spreadsheet
in place of the results. The failure is written to the server log and the run is marked as failed.
When the database couldn't be reached or rejected the query, the job is retried a number of times
over the following hours (Hangfire's automatic retries) and the report's page shows the last run as
**Failed** once the retries run out. A report whose saved definition can't be run at all isn't
retried and shows as **Failed** straight away; open it in the builder, fix it and save it.

**Save schedule** puts it into effect straight away. The report's page and the database's report
list then show it as **Scheduled**. To change a schedule, open the dialog again. To stop it,
click **Remove schedule**. Deleting a report also deletes its schedule.

You need the Builder or Admin role on the database to create or change a schedule. Viewers can
see it (see [Sharing](sharing.md)).

## What the server needs

Scheduled emails need a mail server: the `Email` section of the configuration
(`Web/appsettings.json`, a `usersettings.json` override, or environment variables). See
[Configuring email](mail.md) and [Where settings live](customizing.md#where-settings-live).

They are sent by a background job server that runs inside QueryTree. It's on by default. To turn
it off on an instance, set `RunHangfire` to `false`:

```json
{
  "RunHangfire": "false"
}
```

or, as an environment variable, `RunHangfire=false`. Schedules can still be saved on that
instance, but it won't send them. The test email doesn't need the job server, because it's sent
straight away.

Schedules are stored as [Hangfire](https://www.hangfire.io/) recurring jobs in QueryTree's own
database (SQLite or SQL Server). On SQLite, reports are sent one at a time and only one QueryTree
process may use the file; for production and enterprise installs use SQL Server from the start (see
[Customizing](customizing.md); changing the data store later doesn't bring existing data across).
If several instances share a SQL Server data store, you can leave
the job server on for all of them or turn it off on all but one: Hangfire runs each job only once.

QueryTree doesn't include Hangfire's `/hangfire` dashboard: it shows and controls the jobs of
every organisation on the installation, and QueryTree has no installation-wide administrator to
give it to. A schedule's next run, last run and last result are shown on the report's page.
