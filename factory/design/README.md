# QueryTree — SPA design concept

Static, non-functional HTML mockups for the SPA redesign described in
[`brief.md`](../design/brief.md). Open any page directly in a browser; they share
`shared.css` (design tokens, shell, components) and are cross-linked.

## Pages

| File | Screen from the brief |
|---|---|
| `login.html` | §2 — Login (register / forgot / confirm-email states referenced) |
| `home.html` | §3 — Home "My databases": connection cards (owner, report & schedule counts, status), first-run "invite a technical colleague" path, dashboard stats |
| `connection-new.html` | §3 — Create/edit connection: DB type picker (MSSQL/Postgres/MySQL), credentials, SSH tunnel toggle (password **or** private key), live "Test connection" success feedback, toast |
| `connection.html` | §3/§6 — Connection hub: Reports / Details / **Users** (per-database Admin·Builder·Viewer roles) / **Database model** (table → columns → related tables) tabs, plus the two builder entry points |
| `wizard.html` | §4.3 — Simple guided builder, step 3 (filter/sort/summarise) with live row-count feedback and step recap |
| `builder.html` | §4.2 — **Visual node builder**: node palette, canvas with wired nodes (Data Table ×2 → Join → Filter → Summarise), selection + inspector panel, generated-SQL preview, run bar, zoom controls |
| `report.html` | §4.4 + §5 — Results page: paginated sortable table, Excel export, metadata/audit trail, **schedule & email modal** (frequency/day/time/recipient chips), and both upstream-error and validation-error patterns |
| `team.html` | §6 — Team index: members × per-database permission matrix, org-admin markers, invite flow (incl. "set up a database" onboarding invite), pending/received invitations, destructive-action confirm |
| `account.html` | §2 — Profile & security: identity, org membership, change password, reset-password flow |

## Design decisions (concept)

- **Shell** — fixed dark sidebar (brand, primary nav with badges, organisation card with role) + light topbar (global ⌘K search, notifications). Keeps room for white-label logo/name (brief §7).
- **One error language** — green/red/amber alert cards with distinct copy for *validation* vs *upstream database* failures (both shown on `report.html`), plus field-level inline errors on forms.
- **Permissions drive the UI** — roles rendered as segmented Viewer/Builder/Admin controls (per-database), badges for org admins, and "no entry = no access" made explicit in the team matrix.
- **Safe-by-default affordances** — "Test connection" is a first-class, visible action; destructive buttons are soft-danger with explicit confirm copy; drafts are labelled.
- **Builder** — palette | canvas | inspector split; colour-coded node types; edge labels for relationships; live "last run: N rows" in a run bar; per-node SQL preview in the inspector (transparency without requiring SQL knowledge).
- **Tokens** — indigo primary, slate neutrals, 8/12/16 radii, single shadow scale; Inter font stack. All themable via CSS custom properties to support `Customization` (system name/logo/CSS) later.

No JavaScript — states that would be dynamic (modals, toasts, spinners) are
rendered as representative static snapshots.
