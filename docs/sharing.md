# Sharing databases and reports

In QueryTree, access is given **per database**. Anyone who can see a database can see all of its
reports. How much they can do depends on their role on that database.

| Role | Can do |
|---|---|
| **Viewer** | See the database and its reports, run them, export to Excel, see their schedules |
| **Builder** | Everything a Viewer can, and create, edit, delete and schedule reports |
| **Admin** | Everything a Builder can, and edit or delete the connection, and decide who has access |

Members of the organisation that owns the database are Admins on it automatically. They're shown
as **Org admin · full access** and can't be given a lower role. Everyone else needs a role on each
database they should see. Without one, the database and its reports are invisible to them.

## Giving someone access

Open the database and go to its **Users** tab.

![The Users tab of a database connection](images/connection-users.png)

1. Under **Give someone access**, enter their email address and choose a role.
2. Click **Send invite**.

- **If they already have a QueryTree account**, the database is added to their list straight away,
  and they get an email telling them so.
- **If they don't**, they get an email with a sign-up link. The invitation shows as
  *invitation pending* until they register with that address. Their access starts then.

To change someone's role, click **Viewer**, **Builder** or **Admin** on their row. **Remove
access** takes the database, and all its reports, away from them.

You can also give a person roles on several databases at once from [My team](teams.md).

## Sharing a single report

There's no per-report sharing: give the person a role on the report's database. To send the
results to people who shouldn't have an account, [schedule](scheduling.md) the report to their
email address. They get the results as an Excel attachment.
