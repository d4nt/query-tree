# Running QueryTree with Docker

> **Docker Hub:** releases are published as
> [`thompdaniel/query-tree`](https://hub.docker.com/r/thompdaniel/query-tree) (`docker pull thompdaniel/query-tree:4.0.0`,
> or `latest` for the newest stable release). The old `d4software/querytree` image is from before the
> current version (the React UI, .NET 10) and isn't updated. To run a published image, use its name
> where the commands below say `querytree` as the image; to run your own changes, build it as below.

## Build the image

From the repository root:

```sh
docker build -t querytree .
```

The [Dockerfile](/Dockerfile) builds in three stages: the React UI (`node:26-alpine`), then the
.NET app (`mcr.microsoft.com/dotnet/sdk:10.0`), then a runtime image on
`mcr.microsoft.com/dotnet/aspnet:10.0` (Ubuntu 24.04) with the published app, the React build in
`wwwroot/` and the email templates in `/app/EmailTemplates`. You don't need .NET or Node installed
on the host.

The .NET image tags follow the app's target framework (`net10.0`): the app doesn't start on a
newer major runtime image (`aspnet:11.0` fails with *You must install or update .NET*), so the
SDK, runtime and `TargetFramework` move together, by hand. Dependabot only proposes minor
updates for them.

| Stage | Base image (checked 2026-12-13) | In the final image |
|---|---|---|
| React UI | `node:26-alpine` (Node 26.15) | no (only the built files, 2.4 MB) |
| .NET build | `mcr.microsoft.com/dotnet/sdk:10.0` | no |
| Runtime | `mcr.microsoft.com/dotnet/aspnet:10.0` (Ubuntu 24.04, ASP.NET Core 10.0.16) | yes (351 MB on disk, 100 MB compressed) |

The finished image is **461 MB** on disk (about 133 MB compressed). The `aspnet:10.0` base is
351 MB of that (100 MB compressed); QueryTree's own layers add the rest.

## Run it

```sh
docker run -d --name querytree -p 8080:8080 -v querytree-data:/var/lib/querytree querytree
```

Then open <http://localhost:8080>.

- The app listens on port **8080** in the container (the default for .NET 8 and later images). To
  use another port, set `ASPNETCORE_HTTP_PORTS` (for example `-e ASPNETCORE_HTTP_PORTS=5000`).
- QueryTree's own data is in **`/var/lib/querytree`**: the SQLite database (`querytree.db`, which
  also holds the scheduled-report jobs and uploaded SSH keys, encrypted) and the key file
  (`querytree.key`) that encrypts stored passwords and SSH keys, and the `dataprotection-keys`
  folder that protects sign-in cookies and password-reset links. Mount a volume there, as above, so
  they survive when the container is recreated. Back them up together.
- SQLite suits trying QueryTree out. For production, keep QueryTree's own data on **SQL Server**
  (`Customization__DataStore=MSSqlServer`, see [Customizing](customizing.md)) from the start: with
  SQLite, reports are sent one at a time and only one container may use the file, and changing the
  data store later doesn't bring existing data across.

Stop and start it with `docker stop querytree` and `docker start querytree`.

### Data and the non-root user

The app runs as the image's non-root `app` user, **uid and gid 1654**. `/var/lib/querytree` in
the image belongs to that user (mode `700`), and a new named volume mounted there (as above) takes
that ownership, so nothing else is needed.

- **A host folder** (`-v /srv/querytree:/var/lib/querytree`) must be writable by uid 1654:
  `sudo mkdir -p /srv/querytree && sudo chown 1654:1654 /srv/querytree`.
- **A volume from an older image** that ran as root (the original `d4software/querytree` image,
  or one built from this repository before the image switched to a non-root user) has root-owned
  files. The container then stops at start-up with `SQLite Error 8: 'attempt to write a readonly
  database'`. Hand the files over once:

  ```sh
  docker run --rm -u 0 -v querytree-data:/var/lib/querytree --entrypoint chown querytree \
    -R 1654:1654 /var/lib/querytree
  ```

### Health check

The image has a `HEALTHCHECK`: every 30 seconds it requests the anonymous `/api/v1/settings`
endpoint inside the container ([docker/healthcheck.sh](/docker/healthcheck.sh); the runtime image
has no curl, so it uses bash). `docker ps` shows the container as `healthy` once the app has
started and opened its database, usually within 10 seconds. It finds the port from
`ASPNETCORE_URLS` or `ASPNETCORE_HTTP_PORTS`, and works with `Customization__BaseUri` set.

## Configuration

Any setting can be passed as an environment variable: use the setting's path with `__` (two
underscores) between the levels. For example, `Customization:SystemName` becomes
`Customization__SystemName`:

```sh
docker run -d --name querytree -p 8080:8080 -v querytree-data:/var/lib/querytree \
  -e Customization__SystemName="Acme Reporting" \
  -e Email__SmtpHost=smtp.example.com -e Email__SmtpPort=587 \
  -e Email__SmtpUser=reports@example.com -e Email__SmtpPassword=… \
  -e Email__SenderAddress=reports@example.com \
  querytree
```

The `Email__…` settings are needed for scheduled reports to be sent (see
[Scheduling reports](scheduling.md) and [Configuring email](mail.md)); the background job server
that sends them runs by default (`-e RunHangfire=false` turns it off). All the settings are
described in [Customizing QueryTree](customizing.md).

### Your own key file

By default QueryTree creates `querytree.key` on the volume the first time it saves a password. To
supply the key yourself (for example from a secrets store, or the same key on several servers),
mount it and point `Passwords__Keyfile` at it:

```sh
head -c 32 /dev/urandom > querytree.key          # a new 256-bit key, or your existing file
sudo chown 1654:1654 querytree.key && sudo chmod 600 querytree.key
docker run -d --name querytree -p 8080:8080 -v querytree-data:/var/lib/querytree \
  -v "$PWD/querytree.key":/run/secrets/querytree.key:ro \
  -e Passwords__Keyfile=/run/secrets/querytree.key \
  querytree
```

The file must be readable by uid 1654. A root-owned `600` file can't be read: saving or using a
connection then fails with `Access to the path '/run/secrets/querytree.key' is denied` in the log.
A file other users can read works, but QueryTree logs a warning. Keep the key file: passwords
saved with it can't be read with any other key.

### Behind a reverse proxy

To serve QueryTree from a sub-folder, set `Customization__BaseUri` (for example `/reports`). The
proxy can pass the path on with the prefix or without it; both work. The app writes
`<base href="/reports/">` into the page and builds the links in emails from the `Host` header the
proxy sends, so pass the browser's host and port on. If the proxy handles HTTPS and forwards plain
HTTP to the container, also set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` so the sign-in cookie is
marked `Secure` and rate limits see the client's address, not the proxy's (see
[Security settings](security.md#https)).

[docker/proxy/nginx.conf](/docker/proxy/nginx.conf) is a working nginx example. The Compose file
runs it with a second QueryTree under `/reports` (the `proxy` profile, below).

### Sign-ins after recreating the container

Sign-in cookies, anti-forgery tokens and password-reset links are protected with ASP.NET Core data
protection keys. The image keeps them on the volume (`DataProtection__KeysFolder` is
`/var/lib/querytree/dataprotection-keys`; QueryTree creates the folder, owned by uid 1654 with mode
`700`), so recreating the container keeps everyone signed in. Images built before this setting kept
them inside the container: the first start of a newer image signs everyone out once.

To run several containers behind a load balancer, give them the same keys folder (a shared volume
mounted at the same path, or `DataProtection__KeysFolder` pointing at one), as well as the same
database and key file. See [Security](security.md#aspnet-core-data-protection-keys).

## Querying a database in another container

To reach a database that's only on a Docker network (not published to the host), put QueryTree
on the same network and use the database container's name as the server host:

```sh
docker network create querynet
docker network connect querynet querytree
docker run -d --name some-mysql --network querynet \
  -e MYSQL_ROOT_PASSWORD=secret -e MYSQL_DATABASE=shop mysql:8
```

In QueryTree, connect to host `some-mysql`, port `3306`.

The log may show `Cannot load library libgssapi_krb5.so.2` when QueryTree connects to
PostgreSQL. The PostgreSQL driver looks for Kerberos support, which the image doesn't include. It's
harmless: password logins work without it.

## Docker Compose (development)

[`docker-compose.yml`](/docker-compose.yml) runs a complete development environment: QueryTree
(built from source, on <http://localhost:54182>, with the visual builder on), MailHog for email
(<http://localhost:8025>), and SQL Server, PostgreSQL and MySQL to connect to. The PostgreSQL
container is loaded with a sample sales schema (customers, products, orders, order items).

```sh
docker compose up -d --build          # everything
docker compose up -d postgres mailhog # just the sample database and MailHog
docker compose --profile proxy up -d --build   # also QueryTree under /reports behind nginx
```

The `proxy` profile adds a second QueryTree (`querytree-subfolder`, with
`Customization__BaseUri=/reports` and its own data volume) and nginx in front of it on
<http://localhost:8088/reports/>, configured by [docker/proxy/nginx.conf](/docker/proxy/nginx.conf).

| Service | From the host | From QueryTree in compose | Login |
|---|---|---|---|
| PostgreSQL (sample data) | `localhost:5432` | `postgres:5432` | `querytree` / `querytree`, database `querytree` |
| MySQL | `localhost:3306` | `mysql:3306` | `querytree` / `querytree`, database `querytree` |
| SQL Server | `localhost:1433` | `mssql:1433` | `sa` / `QueryTree!dev` |

The sample data is loaded only when the PostgreSQL volume is first created. To reload it, run
`docker compose down -v`. This deletes all the compose volumes, including QueryTree's data and the
other databases.

See the [development guide](dev.md) for working on QueryTree itself.
