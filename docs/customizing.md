# Customizing QueryTree

QueryTree has settings for changing how your installation looks and behaves. Changing them is not
a change to QueryTree's code, so you don't need to publish your configuration as you would a
change to the source (see the terms of the
[LGPL v3](https://www.gnu.org/licenses/lgpl-3.0.html)).

## Where settings live

Settings are read, in increasing order of priority, from:

1. [`Web/appsettings.json`](/Web/appsettings.json): the defaults that ship with QueryTree.
   `appsettings.<Environment>.json` comes next, if there is one for the environment.
2. `usersettings.json`, if there is one, in the same folder as `appsettings.json` (`Web/` when
   you run from source, the app folder of a published build). It has the same layout as
   `appsettings.json` and only needs the settings you change. It's git-ignored, so your local
   settings stay out of the repository, and it isn't overwritten when you deploy a new version
   over the old one.
3. Environment variables, with `__` (two underscores) between the levels, for example
   `Customization__SystemName="Acme Reporting"`. Use these with [Docker](docker.md).
4. Command-line arguments, for example `dotnet QueryTree.dll --Customization:SystemName="Acme"`.

Settings are read when QueryTree starts: restart it after a change.

## The Customization section

```json
"Customization": {
  "SystemName": "QueryTree",
  "SystemLogo": "/images/querytree_logo.png",
  "ExtraCSS": "",
  "PrivacyLinkUrl": "",
  "PrivacyLinkText": "",
  "AllowAdvancedQuery": true,
  "DataStore": "Sqlite",
  "BaseUri": ""
}
```

- **SystemName**: the application name shown at the top of the sidebar, on the sign-in pages and
  in the browser tab, and in the [scheduled report and invitation emails](mail.md#templates).
- **SystemLogo**: the URL of the image shown next to the name. It can be a path inside the app
  (`/images/...`, served from `Web/wwwroot`) or a full URL on another site. Emails
  include it only when it is a PNG, JPEG or GIF inside the app.
- **ExtraCSS**: the URL of a `.css` file that every page loads after QueryTree's own styles. A
  path starting with `/` is relative to the application, and `BaseUri` is added for you. The
  colours are CSS custom properties (`--primary`, `--surface`, … in
  `Web/Client/src/styles/base.css`), so overriding them in `:root` restyles most of the UI:

  ```css
  :root { --primary: #0f766e; }
  ```

- **PrivacyLinkUrl**: the address of your privacy policy or terms page, linked below the form on
  the sign-in and register pages (it opens in a new tab). Unset (the default), no link is shown.
  It can be a full `https://` or `http://` URL, or the path of a file you add to the app's
  `wwwroot` folder, such as `/privacy.html` (`BaseUri` is added for you). Include the `https://`
  for a page on another site: `example.com/privacy` is taken as a path inside the app. Any other
  kind of address, such as `mailto:`, is ignored, with a warning in the log at startup.
- **PrivacyLinkText**: the text of that link, for example `Privacy and terms`. The default is
  `Privacy policy`.
- **AllowAdvancedQuery**: `true` (the default) offers the [visual node builder](advanced.md) beside the guided wizard,
  which stays the recommended way in. With `false`, everyone builds reports with the wizard.
- **DataStore**: where QueryTree keeps its own data (users, connections, reports, schedules):
  `Sqlite` (the default) or `MSSqlServer`. Set `ConnectionStrings:DefaultConnection` to a
  matching connection string.

  > **Use SQL Server for production and enterprise installs.** SQLite is fine for trying
  > QueryTree and for small single-process installs, but it has two limits that SQL Server
  > avoids: scheduled reports are sent **one at a time** (the job scheduler's SQLite storage runs
  > a single worker, because it would otherwise give each job to every worker), and **only one
  > QueryTree process may use each SQLite file**. With SQL Server the scheduler uses Hangfire's
  > own SQL Server storage with several workers, and several instances can share the database.
  >
  > **Choose it from the start.** Changing `DataStore` on an existing install starts with an
  > empty database: QueryTree doesn't copy users, connections, reports or schedules across.

  For SQLite, keep the trailing `;`, because the job scheduler needs it:

  ```json
  "ConnectionStrings": { "DefaultConnection": "Filename=querytree.db;" }
  ```

  For SQL Server, create an empty database and give QueryTree a login that may create tables
  and schemas in it (`db_owner`, for example). On its first start QueryTree creates its own
  tables (SQL Server types: `nvarchar`, `int`, `bit`, `datetime2`) and the job scheduler adds
  its tables in a `HangFire` schema; later versions update them on start. A database an older
  QueryTree created is upgraded in place (see [Upgrading](upgrading.md#sql-server-data-store)).

  ```json
  "Customization": { "DataStore": "MSSqlServer" },
  "ConnectionStrings": {
    "DefaultConnection": "Server=sql.example.com;Database=QueryTree;User Id=querytree;Password=...;TrustServerCertificate=true"
  }
  ```

  Drop `TrustServerCertificate=true` when the server has a certificate your machine trusts.

- **BaseUri**: to run QueryTree from a sub-folder, such as `https://my.app.com/reports/`, set
  this to the sub-folder (`/reports`). Your reverse proxy may forward requests with that prefix
  removed or left in place. Links in emails, sign-in redirects and the app's own links all
  include the prefix.

### AuthenticationMode (removed)

Older versions had an `AuthenticationMode: "Windows"` setting (sign in automatically with a Windows
account under IIS). It only worked with the old server-rendered pages, which have been removed,
so the setting is now ignored: QueryTree always uses its own accounts (email and password).

## Other settings

- **Email**: the mail server for invitations, password resets and scheduled reports. See
  [Configuring email](mail.md).
- **OpenApi:Enabled**: whether the OpenAPI document of the JSON API is served at
  `/api/v1/openapi.json`. By default it is served in the Development environment only. See
  [the API guide](api.md#openapi-document).
- **RateLimiting**: how many sign-in, registration and password-reset requests one IP address
  can make in a time window. See [Security settings](security.md#rate-limits).
- **RunHangfire**: whether this instance runs the background job server that sends scheduled
  reports. It's on unless you set it to `false`. See [Scheduling reports](scheduling.md).
- **Passwords:Keyfile**: the path of the key file used to encrypt stored database and SSH
  passwords (default `querytree.key` in the working folder). It's created on first use. Keep it
  safe and back it up with the database, because without it the stored passwords can't be read.
  Give every server in a load-balanced setup the same file. On Linux and macOS a new key file is
  readable by its owner only. See also [Building a password manager](password-manager.md) and
  [Security settings](security.md#stored-secrets).
- **DataProtection:KeysFolder**: the folder for the ASP.NET Core data protection keys that protect
  the sign-in cookie, anti-forgery tokens and password-reset links (a relative path is resolved
  against the app folder). Unset, ASP.NET Core uses its default (on Linux
  `~/.aspnet/DataProtection-Keys`); the Docker image sets `/var/lib/querytree/dataprotection-keys`.
  QueryTree creates a missing folder readable by its owner only. Give every server in a
  load-balanced setup the same folder, or a cookie from one server is rejected by the others. See
  [Security settings](security.md#aspnet-core-data-protection-keys).
