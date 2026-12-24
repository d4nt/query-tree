# Security policy

QueryTree stores database credentials and runs queries against your databases, so we take
security reports seriously. Thank you for helping keep its users safe.

## Reporting a vulnerability

**Please don't report security problems in public GitHub issues, discussions or pull requests.**

Report them privately through GitHub instead:

1. Open the repository's **Security** tab.
2. Choose **Report a vulnerability**.
3. Fill in the form. Only the maintainers can see it.

GitHub's guide explains the steps:
[Privately reporting a security vulnerability](https://docs.github.com/code-security/security-advisories/guidance-on-reporting-and-writing-information-about-vulnerabilities/privately-reporting-a-security-vulnerability).

A useful report includes:

- what an attacker can do, and what access they need first (none, any signed-in user, an
  organisation admin, network access to the server…)
- the QueryTree version or Docker image tag, how it's deployed, and the database type if it matters
- steps to reproduce it, or a proof of concept
- any ideas you have for a fix

If you've already opened a public issue by mistake, please don't add details there. Send the
details privately; we'll take it from there.

## What happens next

QueryTree is a small open-source project maintained on a best-effort basis. We'll acknowledge
your report, confirm whether it's a vulnerability and how serious it is, and work on a fix
privately. Once a fixed version is available we'll publish a GitHub security advisory, crediting
you if you'd like to be credited. Please give us a reasonable chance to release a fix before you
disclose the problem publicly.

## Supported versions

There are no numbered releases yet. Security fixes go to the default branch and to the
`thompdaniel/query-tree` Docker image built from it, so run the latest image or a build of the latest
source. Once there are numbered releases, fixes will go into the latest release.

## Scope

In scope: the QueryTree web app and its `/api/v1` API, the SQL it generates, how it stores
credentials and keys, scheduled report emails, and the official Docker image and
`docker-compose.yml` defaults.

Out of scope:

- vulnerabilities in the databases you connect QueryTree to, or in their configuration
- problems that need someone to already be an administrator of the server QueryTree runs on
- deployments that ignore the documented setup (for example, serving QueryTree over plain HTTP
  on the public internet)
- the development-only credentials in `docker-compose.yml` and the docs
- reports from automated scanners that don't show a real way to exploit the problem
