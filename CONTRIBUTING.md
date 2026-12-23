# Contributing to QueryTree

Thanks for helping. QueryTree is LGPLv3; by contributing you agree your changes are released under
the same license ([LICENSE](LICENSE)).

## Ways to help

- **Report a bug or suggest an improvement**: open a GitHub issue. Say what you did, what you
  expected and what happened; the database type (SQL Server, PostgreSQL, MySQL, Snowflake) and the
  QueryTree version or image tag help a lot.
- **Report a security problem**: privately, never in a public issue. See [SECURITY.md](SECURITY.md).
- **Send a change**: see below. For anything larger than a small fix, open an issue first so we can
  agree on the approach before you spend time on it.

## Set up

[docs/dev.md](docs/dev.md) is the full guide. In short, you need the .NET 10 SDK and Node.js 22.18+
(24 recommended):

```sh
dotnet run --project ./Web                 # backend, http://localhost:54182
cd Web/Client && npm install && npm run dev  # SPA, http://localhost:5173
docker compose up -d postgres              # optional: a seeded database to query
```

[AGENTS.md](AGENTS.md) describes the repository layout and the conventions the code follows
(engine SQL safety, the `/api/v1` conventions, SPA data hooks, migrations for both data stores).
Please read the parts that cover the area you change.

## Tests

Run what your change touches before you open a PR; CI runs all of it.

```sh
dotnet test ./Tests/Tests.csproj          # engine unit tests, no database needed
dotnet test ./ApiTests/ApiTests.csproj    # API integration tests (temp SQLite)
(cd Web/Client && npm run typecheck && npm test)   # SPA type-check + unit tests
(cd Web/Client && npm run e2e:install)    # once: downloads Chromium for Playwright
(cd Web/Client && npm run e2e)            # Playwright flows (needs `docker compose up -d postgres`)
```

Every line runs from the repository root. `docs/dev.md` (Tests) has the details.

New behaviour needs a test: engine changes in `Tests/`, API changes in `ApiTests/` (a new route
also needs a row in the authorisation matrix), graph or form logic in `Web/Client/tests/unit/`.

## Pull requests

- Branch from `master` (contributors without write access fork the repository and branch there), one focused change per PR, with a description of what and why.
- Update the docs in `docs/` (and screenshots in `docs/images/` if a pictured page changed) when
  behaviour changes.
- Keep `Engine/` free of ASP.NET and EF dependencies, and never build SQL by concatenating user text.
- CI must be green. A maintainer reviews and merges.
- PRs from a fork: the `trusted-source` check fails on purpose for any fork PR (CI doesn't run
  untrusted code with repository access). That is expected; a maintainer re-pushes your change to
  an in-repo branch to carry it forward, and the full CI runs there.

## The software factory

Planned work and decisions are plain files in `factory/tasks/` and `factory/decisions/`, advanced
one step at a time by the `/software-factory` skill, with the `/issue-bot` skill triaging issues
into tasks. See [factory/README.md](factory/README.md) for the formats and the PR workflow. If you
work on a task, say so in its issue or PR, and update its file (`python factory/scripts/lint.py`
checks them) as part of your PR.

## Community

Be respectful and constructive: assume good faith, critique code and ideas rather than people, and
welcome newcomers. Maintainers may edit or remove contributions and comments that aren't, and may
block repeat offenders. There is no separate code of conduct document at the moment.
