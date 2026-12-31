# Upgrading from an older QueryTree

This guide is for installs of the **legacy QueryTree**: the version with server-rendered pages
(jQuery UI) that ran on .NET Core 2 to .NET 6, up to the last release of February 2024. The
current version (React UI, .NET 10) keeps all of your data: users, teams, database connections and
their stored passwords, reports, schedules and invitations.

What happens when the new version starts on your old database:

- **The database is upgraded automatically.** The legacy app built its tables with its own
  migrations (2017 and 2018). They were replaced by a single new migration that creates the same
  tables, so on the first start QueryTree recognises a legacy database, adds anything an older
  legacy release didn't create (the `Secrets` table, the `DatabaseConnections.SshServer` column),
  and records the new migration as applied. Later migrations (such as the SSH host key column)
  then apply as usual. Nothing is deleted or rewritten. The log shows one
  warning when it happens:

  ```
  warn: QueryTree.LegacySchemaUpgrade[0]
        Upgrading a legacy QueryTree database (migrations 20170906223136_Initial Version, ...) to the 20261128193854_Initial schema.
  ```

- **Users sign in with their existing email and password.** Passwords are re-hashed with the
  current settings the first time each user signs in. Expect everyone to have to sign in again
  after the upgrade.
- **Stored database passwords and SSH keys still decrypt**, as long as QueryTree finds the same
  key file (see [Keep the key file](#keep-the-key-file)). Secrets saved after the upgrade use
  AES-GCM; the old AES-CBC ones keep working beside them.
- **Reports open and run as before.** The node graphs saved by the old builder and wizard are read
  as they are (nothing is converted in the database); a report is stored in the current format the
  next time you save it.
- **SSH tunnels pin the server's host key.** Legacy QueryTree accepted any SSH host key. Each
  connection that uses SSH now records its server's key on its next successful connection and
  refuses a different one after that (see [SSH host keys](security.md#ssh-host-keys)).
- **Schedules keep their settings and are sent by the new version** (see
  [Scheduled reports](#scheduled-reports) for what to expect on the first start).

## Before you start

1. **Stop QueryTree.** Don't run the old and the new version against the same database.
2. **Back up the database and the key file together** (see below). The upgrade can't be undone in
   place: going back means restoring this backup.
3. Install the [ASP.NET Core 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0) if
   you run QueryTree from binaries (not needed for Docker).

### Back up

**SQLite** (the default data store): the database is the file named in
`ConnectionStrings:DefaultConnection` (`querytree.db` in the folder QueryTree runs from, unless
you changed it). With QueryTree stopped, copy it, any `querytree.db-wal` / `querytree.db-shm`
files next to it, and the key file (`querytree.key` in the app folder, or the path in
`Passwords:Keyfile`):

```sh
mkdir -p ~/querytree-backup
cp -p querytree.db* querytree.key ~/querytree-backup/
```

**SQL Server** (`Customization:DataStore` set to `MSSqlServer`): take a full backup of the
QueryTree database, for example in `sqlcmd` or SQL Server Management Studio:

```sql
BACKUP DATABASE [QueryTree] TO DISK = N'/var/opt/mssql/backup/querytree-before-upgrade.bak' WITH COPY_ONLY, INIT;
```

and copy the key file as above.

**Docker:** the database and key file are on the volume mounted at `/var/lib/querytree`. With the
container stopped, archive the volume (here called `querytree-data`; `docker inspect querytree`
shows the name under `Mounts`):

```sh
docker stop querytree
docker run --rm -v querytree-data:/data -v "$PWD":/backup alpine \
  tar czf /backup/querytree-data-before-upgrade.tgz -C /data .
```

## Keep the key file

The key file (`Passwords:Keyfile`, default `querytree.key`) encrypts the database passwords, SSH
passwords and SSH keys stored in QueryTree. **The new version must use the same file.** If it
can't find one, it creates a new key file the first time it needs a key, and the old passwords can
no longer be decrypted: each database connection then needs its password (and SSH password or key)
entered again.

- A relative path is resolved against the app folder (the folder QueryTree runs from), as before.
  If you deploy the new version to a new folder, copy `querytree.key` into it, or set
  `Passwords:Keyfile` to an absolute path.
- The old version wrote a 128-bit key; the new version keeps using it (it only creates 256-bit
  keys for new installs). There is nothing to convert.
- On Linux, restrict the file to the account QueryTree runs as: `chmod 600 querytree.key`. The new
  version logs a warning if other users can read it. See [Security settings](security.md#stored-secrets).
- Load-balanced installs share one key file between servers, as before.

## Upgrade

### From binaries

1. Build or download the new version (see *Build a release* in the [README](../README.md#build-a-release)).
2. Put it in the app folder, or a new one. Bring across:
   - your database file (SQLite) and `querytree.key`, if they lived in the old app folder;
   - the `DataProtection:KeysFolder` folder, if you set one inside the old app folder (without it
     everyone signs in again; see [Security settings](security.md#aspnet-core-data-protection-keys));
   - your settings: anything you changed in the old `appsettings.json` goes in a
     `usersettings.json` next to the new `appsettings.json` (see [Configuration changes](#configuration-changes)),
     so it isn't lost on the next upgrade.

   The `EmailTemplates` folder (scheduled report and invitation emails) is part of the published
   output, next to `QueryTree.dll`; it needs no separate copy.
3. Start it from the app folder, so the key file, `wwwroot` and `EmailTemplates` are found:

   ```sh
   cd /path/to/querytree
   dotnet QueryTree.dll
   ```

4. Check the log for the `LegacySchemaUpgrade` warning above, then sign in.

### With Docker

The image keeps its data in the same place as the old one: the volume at `/var/lib/querytree`,
with `ConnectionStrings__DefaultConnection` and `Passwords__Keyfile` pointing at it. Pull the new
image (see [Running with Docker](docker.md)), remove the old container and start a
new one **on the same volume**:

```sh
docker pull thompdaniel/query-tree:4.0.0
docker rm querytree
# The old image ran as root; the new one runs as the non-root user 1654, so hand it the files:
docker run --rm -u 0 -v querytree-data:/var/lib/querytree --entrypoint chown thompdaniel/query-tree:4.0.0 \
  -R 1654:1654 /var/lib/querytree
docker run -d --name querytree -p 8080:8080 -v querytree-data:/var/lib/querytree thompdaniel/query-tree:4.0.0
```

- **It runs as a non-root user now** (uid 1654). Without the `chown` step above, the files the
  old image wrote are owned by root and the new container stops at start-up with `SQLite Error 8:
  'attempt to write a readonly database'`. For a host folder mounted with `-v /path:...`, run
  `sudo chown -R 1654:1654 /path` instead. See [Running with Docker](docker.md#data-and-the-non-root-user).
- **The port changed:** the old image listened on port 80 in the container (`-p 8080:80`); the new
  one listens on **8080** (`-p 8080:8080`). Update your reverse proxy or port mapping.
- Pass the same environment variables (`-e ...`) you used before. The image name changed too: the
  old `d4software/querytree` image on Docker Hub is the legacy version.
- If you ran the old image without `-v`, Docker put the data in an anonymous volume
  (`docker inspect querytree` lists it under `Mounts`). Copy it out before removing the old
  container: `docker cp querytree:/var/lib/querytree ./querytree-data`, then mount that folder
  (`-v "$PWD/querytree-data":/var/lib/querytree`) after `sudo chown -R 1654:1654 querytree-data`.

### SQL Server data store

The same automatic upgrade runs on SQL Server (`Customization:DataStore` set to `MSSqlServer`).
On SQL Server it also renames one column: the legacy schema spells it
`UserDatabaseConnections.CreatedById` and the new code reads `CreatedByID`. The upgrade renames
the column, its index and its foreign key to the new spelling, so it works whatever the
database's collation. (Earlier versions of this guide said to rename the column by hand in a
database with a case-sensitive collation; if you did, that's fine too.)

After the first start, `SELECT MigrationId FROM __EFMigrationsHistory` lists the three legacy
migrations, `20261128193854_Initial` and the migrations after it.

**Hangfire's tables** (the `HangFire` schema) stay as Hangfire 1.7 left them, at schema version
7: Hangfire 1.8 works with them, but its upgrade to version 8 rebuilds tables, and it only does
that when told to (`EnableHeavyMigrations`), which QueryTree doesn't. Background jobs, the
schedules' recurring jobs and their history are all kept.

What was tested (`ApiTests/LegacySqlServerUpgradeApiTests.cs`, against SQL Server 2022, in a
database with the server's default collation `SQL_Latin1_General_CP1_CI_AS` and in one with the
case-sensitive `Latin1_General_CS_AS`): a database as the last legacy release created it (its
migrations as EF Core 6 applies them, Hangfire.SqlServer 1.7.32's tables) with users, a
connection, reports, a schedule and its recurring job. The app upgrades it on start; users sign
in, reports load and run, stored passwords decrypt with the old key file, the schedule and its
job are kept and can be changed, and with `RunHangfire` on, the job server starts and sends the
schedule's catch-up run. Keep your backup until you have checked the same on your install.

## Configuration changes

Settings keep their names (`Email`, `ConnectionStrings`, `Passwords`, `Customization`); these
behave differently:

- **`usersettings.json` now loads in every environment.** It sits next to `appsettings.json`,
  overrides it, and is itself overridden by environment variables and the command line. Older
  versions loaded it only in the Development environment, and the .NET 6 release not at all. If an
  old `usersettings.json` is lying in the app folder (for example from development), check it:
  it now applies in production. See [Where settings live](customizing.md#where-settings-live).
- **`RunHangfire` now defaults to on.** The background job server that sends scheduled reports
  runs unless `RunHangfire` is `false`. In the last legacy release (.NET 6) it ran only when
  `RunHangfire` was `true`, so on an install that never set it, **schedules weren't being sent**,
  and they start being sent after the upgrade. Set `RunHangfire=false` on any instance that
  shouldn't send them.
- **`RunHangfire` must be `true` or `false`.** Any other value (for example `yes` or `1`) stops
  QueryTree at startup with an error naming the setting. Empty or unset means on.
- **The `/hangfire` dashboard is gone.** It showed and controlled every organisation's jobs, and
  there is no installation-wide administrator to give it to. Each report's page shows its
  schedule's next run, last run and last result instead. Remove any links or proxy rules for
  `/hangfire`.
- **`Customization:AuthenticationMode` is ignored.** Windows sign-in (`"Windows"`, under IIS) is
  no longer supported; everyone signs in with email and password. Accounts that Windows sign-in
  created automatically have a made-up `user@DOMAIN.local` email and a random password, so those
  users can't sign in or reset their password by email. They can register again with their real
  email address, and an admin of each database connection can then give the new account access.
- **The mail server's TLS certificate is now checked.** Older versions accepted any certificate. If
  your mail server uses a self-signed, private-CA, expired or mismatched certificate, **email stops** after
  the upgrade (invitations, password resets, scheduled reports) until you fix the certificate, add a
  private CA to the system trust store, or set `Email:AllowInvalidCertificate` to `true`. See [Configuring email](mail.md).
- New settings you may want: `RateLimiting` (sign-in attempt limits, see
  [Security settings](security.md#rate-limits)) and `Customization:AllowAdvancedQuery` (now `true` by
  default) for the [visual node builder](advanced.md).

## MySQL connections

QueryTree now reaches MySQL with the MySqlConnector driver instead of Oracle's MySql.Data. Existing
connections need no changes: TLS is still used when the server offers it, and the timeouts are the
same (15 seconds to connect, 30 seconds for a query). A few results look different:

- `TIMESTAMP` values no longer end in `Z` or `+00:00`. The date and time are the same; the suffix
  wasn't reliable, as MySQL returns them in the server's time zone.
- `CHAR(36)` values are shown exactly as stored. A GUID stored in capitals used to be shown in lower
  case, and an empty value made the whole report fail.
- `YEAR` columns, and dates grouped by year, are aligned left in the results table instead of right.
- **Test connection** with a database the user can't open now says so, with MySQL's own message,
  instead of asking you to check the username and password.

Excel exports and scheduled emails contain the same values as before, apart from capitals in
`CHAR(36)` columns. Dates that aren't real dates (`0000-00-00`, `2024-00-00`) are still shown as `0001-01-01`.

## Scheduled reports

- Schedules, their recipients and times are kept, and so are the background jobs the old version
  created for them. On its first start the new version sends **one catch-up run** of any
  schedule whose time passed while QueryTree was stopped (or while no job server was running, see
  `RunHangfire` above). To review schedules before anything is sent, start the new version with
  `RunHangfire=false`, remove the schedules you no longer want (frequency *None* in the schedule
  dialog), then restart without it.
- Emails from schedules made in the old version link to the new report page (`/reports/5`). Links
  in emails sent *before* the upgrade (`/Queries/Details/5`, or `/legacy/Queries/Details/5`)
  still work: they redirect to `/reports/5`, after sign-in if needed.
- Times are still UTC, as before. See [Scheduling reports](scheduling.md).

## Rolling back

Restore the backup you took and run the old version:

- **SQLite / Docker:** stop the new version, put the backed-up `querytree.db` (and its `-wal` /
  `-shm` files, if any) and `querytree.key` back in place, or restore the volume:

  ```sh
  docker stop querytree && docker rm querytree
  docker run --rm -v querytree-data:/data -v "$PWD":/backup alpine \
    sh -c 'rm -rf /data/* && tar xzf /backup/querytree-data-before-upgrade.tgz -C /data'
  ```

  then start the old image (port 80 in the container) on that volume.
- **SQL Server:** `RESTORE DATABASE [QueryTree] FROM DISK = N'...' WITH REPLACE`.

Changes made in the new version after the upgrade (new reports, users, passwords) are lost when
you restore. Don't point the old version at the upgraded database instead: passwords saved by the
new version are encrypted in a format the old one can't read, and reports and background jobs
saved by the new version aren't guaranteed to load in it.
