---
title: Upgrade guide for existing QueryTree installs
status: done
priority: p1
initiative: release
phase: 5
use_case: Existing users upgrade
tags: [docs, compatibility]
depends_on: [versioned-query-schema]
branch: claude/epic-newton-aljqsw
pr: 47
created: 2026-11-30
updated: 2026-12-10
---

## Context

Existing installs run the 2017-era app on .NET Core with its own EF migrations. Phase 1 deleted
those migrations and generated a single new `Initial` migration, so an existing database will
not upgrade by itself. Users also have saved queries, Hangfire jobs, AES-CBC encrypted secrets
and a keyfile. They need a tested, documented path.

## Acceptance criteria

- [x] Tested on a database created by the last legacy release (SQLite): schema upgrade, saved
      reports open and run, schedules still fire, secrets still decrypt
- [ ] Same on SQL Server: moved to `legacy-upgrade-sql-server-check`
- [x] If the schema can't be migrated automatically, a script or startup step that bridges it
- [x] `docs/upgrading.md`: backup, keyfile, config changes (`usersettings.json`), Docker volume, rollback
- [x] Linked from the README and docs/readme.md
- [ ] Linked from the release notes: now a criterion of `release-workflow`

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5). Raised to p1: without it, existing
  users can't move to the new version.
- 2026-12-02: from `restore-migration-regressions` (PR #10), the guide must cover: `usersettings.json` now loads in every environment (pre-.NET 6 it loaded only in Development); `RunHangfire` defaults to on and any value other than true/false stops startup; the `/hangfire` dashboard was removed.
- 2026-12-09: done on `claude/epic-newton-aljqsw`. The legacy schema did not upgrade by itself
  (`Migrate()` fails with "table AspNetRoles already exists": the new `Initial` isn't in the legacy
  `__EFMigrationsHistory`). Added `Web/Models/LegacySchemaUpgrade.cs`, run in `Program.cs` before
  `Migrate()`: on a database whose history has the legacy `20170906223136_Initial Version` and not
  the new `Initial`, it adds what older legacy migrations left out (`Secrets`, `SshServer`) and
  records `Initial` as applied, in one transaction (SQLite and SQL Server SQL). Fixture
  `ApiTests/Fixtures/legacy-sqlite.sql`: the deleted migrations (`41b2cdc^`) applied by EF Core 6.0.11,
  data written by copies of the legacy PasswordManager (AES-CBC, 128-bit key) and Identity V3
  (PBKDF2-SHA256) hashing, and a recurring job written by Hangfire 1.7.32 + Hangfire.SQLite 1.4.2
  (the last release's versions). `ApiTests/LegacyUpgradeApiTests.cs` covers: Migrate fails without
  the bridge; startup bridges and keeps every row; older legacy databases; new databases untouched;
  legacy users sign in (password re-hashed), legacy builder/wizard reports served at the current
  SchemaVersion and run; AES-CBC secrets decrypt; the schedule and its Hangfire 1.7 job load
  (next run shown). Also checked by hand with the published app (`RunHangfire` on, an SMTP sink):
  the legacy job fired once on start (catch-up run) and sent one email with the rewritten report link.
  That run found two bugs, fixed here: (1) scheduled emails from legacy jobs linked to the removed
  `/Queries/Details/{id}` page, now rewritten to `/reports/{id}` at send time
  (`SpaLinks.UpgradeLegacyLink`, applies to every legacy schedule); (2) every Hangfire worker ran the
  same job (Hangfire.SQLite hands one job to all 20 workers) and `EmailSenderService`, the "just
  sent" guard from 2018, was registered Transient since 2019, so each schedule sent ~20 copies; now a
  singleton (test in `ScheduleApiTests`), and the schedule dialog's test email goes through a new
  `IScheduledEmailManager.SendTestEmail` that skips the guard (the job's `BuildScheduledEmail`
  signature is unchanged, since stored Hangfire jobs reference it). Not verified: SQL Server (no server in this environment;
  the bridge's SQL Server statements and the `CreatedById`/`CreatedByID` case-sensitive collation
  note are untested, stated in docs/upgrading.md); the Docker commands in the guide (no Docker
  daemon here); rollback (documented as restore-the-backup only). Found, not fixed: `dotnet publish`
  output has no `EmailTemplates` folder, so the README's `dotnet dist/QueryTree.dll` can't send
  scheduled or invite emails (docs/upgrading.md says to copy it; the Docker image copies it);
  Hangfire.SQLite 1.4.2 still hands each job to every worker (now harmless for emails, but worth
  replacing the storage).
- 2026-12-10: answered the Defence (round 1). D1: `EmailSenderService` is lock-only (no unlocked read);
  `BuildScheduledEmail` clears the mark (`ClearDelivered`) and rethrows when the send fails, so
  Hangfire's retry runs (test `ScheduledEmailGuard_FailedSend_DoesNotSuppressTheRetry`). D2: criteria
  reworded; SQL Server -> `legacy-upgrade-sql-server-check`; release notes -> `release-workflow`.
  D3: follow-ups `publish-includes-email-templates`, `replace-hangfire-sqlite-storage`. D4: see
  `scheduled-report-emails-hide-query-failures`.
- 2026-12-10: CI's dependency scan failed on a new High advisory (CVE-2026-128145,
  GHSA-jhxf-6qff-p2jg) against `Microsoft.Bcl.Cryptography` 10.0.15, pulled in by
  `Microsoft.Data.SqlClient` 8.0.0. It has nothing to do with this change, but it blocks the merge: the
  Microsoft 10.0.15 packages move to 10.0.16, and `Microsoft.Bcl.Cryptography` 10.0.16 is pinned directly.
