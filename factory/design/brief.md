# QueryTree — Frontend Design Brief

**Purpose of this document:** a capability catalog of the current QueryTree web application, for a frontend designer re-designing the UI. It describes *what the app does and what the user can do* — not the implementation. The redesign should cover all of the capabilities listed here.

---

## 1. What QueryTree Is

QueryTree is an ad-hoc reporting application for non-technical users. A user connects one or more databases (Microsoft SQL Server, PostgreSQL, MySQL) to the app, then builds reports against those databases **without writing SQL** — either via a visual, node-based query builder or a guided step-by-step wizard. Reports can be viewed, exported to Excel, and scheduled for automated email distribution. Users can be organised into teams/organisations with per-database permission levels.

**Primary personas:**
- **Business user / report viewer** — wants to run a report, see the data, maybe export it.
- **Report builder** — assembles reports from database tables without SQL knowledge.
- **Admin / IT** — sets up database connections (incl. SSH tunnels), manages team members and permissions.

**Key design context:**
- Desktop-first web app (current UI is desktop-oriented; no mobile layout exists).
- No code should be required of end users; SQL is generated behind the scenes.
- The app must feel "safe" — users should see validation, connection status, and clear errors when a query fails against the target database.
- All screens are cookie-authenticated; anonymous users only see login/register and privacy pages.

---

## 2. Account & Authentication

| Capability | Notes |
|---|---|
| Register (sign up with email + password) | Email confirmation flow (confirm email, resend) |
| Log in / log out | Email + password |
| Forgot password | Request reset link → set new password (with confirmation states) |
| Change password | From the account page |
| Account / profile page | Shows current user's name and email; entry point to change password |
| Session | Cookie-based; anonymous access only to login/register/privacy |

---

## 3. Database Connections

A "connection" is a registered database the organisation can build reports on.

- **Connection list ("My Databases" — the home screen):** each card shows name, description, who administers it, report count, and scheduled-report count. First-run state offers two paths: *connect a database yourself* or *invite a technical colleague*.
- **Create / edit a connection:**
  - Database type: **MSSQL, PostgreSQL, or MySQL** (type changes the form/defaults)
  - Server host, port, database name, username, password
  - Optional **description**
  - Optional **SSH tunnel**: use-SSH toggle, SSH server, SSH port, SSH username + password, *or* SSH private key file (upload, keyed per user, reusable)
  - **Test connection** — validates credentials and live connectivity before saving; shows success/failure feedback
- **Connection details page (tabs):**
  - *Reports* — reports built on this database (view / edit / delete depending on permission)
  - *Details* — read-only summary of the connection settings (password never shown)
  - *Users* — per-connection access management (admin only): assign or change a user's role for *this* database
  - *Database model* — browse the database schema: pick a table, see its columns and its relationships to related tables (used by the simple builder to suggest related tables)
- **Connection lifecycle:** create, edit, delete (admin only). Deleting a database connection is destructive for its reports.
- **Connection ownership:** every connection has an administering owner, displayed to other users.

---

## 4. Reports (Queries)

A report is a saved, named query against one database connection.

### 4.1 Report metadata
- **Name, description** (free text)
- **Authorship & audit trail:** created by / created at, last updated by / last updated at (shown on report pages)
- **Lifecycle:** create, edit, delete (permission-dependent — see §7)
- Reports are grouped **under a database connection** in the navigation, but also reachable as a flat list.

### 4.2 Advanced query builder (visual node graph)
The signature feature. A drag-and-drop **workspace canvas** (a query graph) where the user assembles a pipeline of nodes:

| Node | Purpose |
|---|---|
| **Data Table** | Starting point — pick a table (and optionally its related tables) from the connection |
| **Join** | Combine two data sets with a join (inner/left, on matching columns) |
| **Filter** | Where-clause conditions (column, operator, value) |
| **Select** | Choose which columns/fields flow onward (projection) |
| **Sort** | Order by one or more columns, asc/desc |
| **Summarize** | Group-by + aggregations (e.g. count, sum) |
| **Extract** | Transform derived values (e.g. date parts) |
| **Append** | Stack/union two data sets |

- Nodes are dragged onto the canvas, configured via an options panel, and **wired together** to form the query.
- The engine generates SQL per target database dialect (MSSQL / Postgres / MySQL).
- A **database model explorer** (see §3) supports picking tables/columns/relationships.
- This builder is optional/feature-flagged: sites can enable the "advanced query builder" or force everyone onto the simple builder.

### 4.3 Simple query builder (guided wizard)
A linear, step-based alternative for non-technical users:
1. **Select a table** (with option to pull in data from related tables)
2. **Choose which columns** to include (checkbox lists, with row counts)
3. **Filter / sort / summarize** the data (guided equivalents of the node features)
4. **Review the result** before saving

Every step shows live feedback (e.g. row counts) and a "building your report" progress/loading state.

### 4.4 Report results page
- **Live results table** of the report (server-side paginated):
  - Pagination (start / prev / next / end, "rows X to Y of Z")
  - Column sorting, searching/filtering the displayed results
- **Export as Excel** — one-click download of the full result set as a styled .xlsx file
- **Schedule & email** — see §5
- Report metadata (author, dates) in the page chrome.
- **Error states:** when the query fails against the target database, a clear "upstream error" message must be surfaced (this is a distinct failure mode from validation errors).

---

## 5. Scheduling & Email Distribution

Any report can be scheduled for automated emailing (from the report page, in a modal/dialog):

- **Frequency:** daily, weekly (pick day of week), or monthly (pick day of month, 1–31)
- **Time of day:** 24-hour time picker
- **Recipients:** free-form, multi-address email list (comma/line separated), validated
- **Save / update / remove** the schedule; the existing schedule is pre-loaded and edit-locked while pending
- Emails include the report name, a link back to the report, and the results attachment.
- Schedules are counted per-database on the home screen (gives admins visibility).

---

## 6. Organisation & Team Management

- **Organisation** — the tenant that owns users, connections and reports (name shown in the session).
- **Team page ("My Team"):**
  - List of members with their email and, per database, their permission level
  - Mark which members are **Organisation Admins**
  - Invite / remove members
- **Invitations:**
  - Invite by email address; invitee receives a link and registers/accepts
  - Invitations page: list pending/received invitations and act on them (accept/decline)
  - Invites double as the "get someone else to set up a connection" onboarding path
- **Per-connection access management** (from the connection's *Users* tab): assign each user one of three roles for that database:
  - **Admin** — full control: edit connection, manage users, delete connection and its reports
  - **Report Builder** — can create/edit reports, but not the connection or access list
  - **Report Viewer** — can only run and view reports
  - No entry = **no access** to that database at all
  - Access checks drive UI visibility throughout (buttons/links appear or disappear by role)

---

## 7. Cross-Cutting UI Concerns

- **Error handling:** a single, consistent error pattern — validation errors (field-level + summary), "not found / no access" (deliberately does not reveal existence), upstream database errors (distinct, with server detail hidden), and generic internal errors.
- **Loading states:** connection setup, "connecting to your database" during introspection, report building, result fetching.
- **Empty states:** no connections (first-run onboarding), no reports on a database, no invitations.
- **Confirmation dialogs:** destructive actions (delete connection, delete report, remove user) require explicit confirmation.
- **Customisation by site owner:** system name, logo, and extra CSS are injected globally (the design system should accommodate white-label-ish theming).
- **Permissions-driven UI:** most pages render differently by role; the redesign must preserve (ideally improve) the distinction between viewer / builder / admin affordances.

---

## 8. Inventory of Screens (current app, as reference)

| Screen | Purpose |
|---|---|
| Login / Register / Confirm email / Forgot & reset password / Privacy | Auth |
| **Home — connection list** | Dashboard; first-run onboarding |
| Connection create / edit (+ SSH options, test) | Manage connections |
| **Connection details** (Reports / Details / Users / Model tabs) | Per-database hub |
| **Create report — simple wizard** | Guided report building |
| **Create/edit report — advanced node builder** | Visual query graph |
| **Report details** | Results, export, schedule & email, metadata |
| Team index / invite / remove | Member management |
| Invitations | Pending invitations |
| Account index / change password | Profile & security |

---

## 9. Integration Notes for the Redesign

- A **versioned JSON API (`/api/v1`)** exists precisely to back a new SPA frontend: sessions, connections (CRUD + test + schema), queries (CRUD + results + columns + Excel export), schedules, organisation/invitations. Conventions: camelCase, ISO dates, one error envelope, cookie auth with anti-forgery token for mutations (see `docs/api.md`).
- The legacy UI is jQuery + Knockout + Razor; the redesign is expected to be a modern SPA that replaces it, but **server-side behaviour (auth, permissions, scheduling, SQL generation) does not change**.
- The report builder remains the hardest screen: it needs a 2D canvas (nodes, edges, per-node config panels, live table picker fed by the database model), or a deliberately simplified alternative interaction — but all node capabilities in §4.2 must remain reachable.
