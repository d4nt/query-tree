# Running QueryTree with Docker

> **Docker Hub:** the old `d4software/querytree` image on Docker Hub is from before the current
> version (the React UI, .NET 10) and hasn't been updated. Until releases publish a new image
> (`factory/tasks/release-workflow.md`), build the image yourself from this repository, as below.

## Build the image

From the repository root:

```sh
docker build -t querytree .
```

The [Dockerfile](/Dockerfile) builds in three stages: the React UI (Node 24), then the .NET app
(`dotnet/sdk:10.0`), then a runtime image on `dotnet/aspnet:10.0` with the email templates
copied in. You don't need .NET or Node installed on the host.

## Run it

```sh
docker run -d --name querytree -p 8080:8080 -v querytree-data:/var/lib/querytree querytree
```

Then open <http://localhost:8080>.

- The app listens on port **8080** in the container (the default for .NET 8 and later images).
- QueryTree's own data is in **`/var/lib/querytree`**: the SQLite database (`querytree.db`) and
  the key file (`querytree.key`) that encrypts stored database passwords. Mount a volume there,
  as above, so they survive when the container is recreated. Back up both together.

Stop and start it with `docker stop querytree` and `docker start querytree`.

## Configuration

Any setting can be passed as an environment variable: use the setting's path with `__` (two
underscores) between the levels. For example, `Customization:SystemName` becomes
`Customization__SystemName`:

```sh
docker run -d --name querytree -p 8080:8080 -v querytree-data:/var/lib/querytree \
  -e Customization__SystemName="Acme Reporting" \
  -e Customization__AllowAdvancedQuery=true \
  -e Email__SmtpHost=smtp.example.com -e Email__SmtpPort=587 \
  -e Email__SmtpUser=reports@example.com -e Email__SmtpPassword=… \
  -e Email__SenderAddress=reports@example.com \
  querytree
```

The `Email__…` settings are needed for scheduled reports to be sent (see
[Scheduling reports](scheduling.md) and [Configuring email](mail.md)); the background job server
that sends them runs by default (`-e RunHangfire=false` turns it off). All the settings are
described in [Customizing QueryTree](customizing.md).

Behind a reverse proxy in a sub-folder, set `Customization__BaseUri` (for example `/reports`).
If the proxy handles HTTPS and forwards plain HTTP to the container, also set
`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` so the sign-in cookie is marked `Secure` (see
[Security settings](security.md#https)).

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

## Docker Compose (development)

[`docker-compose.yml`](/docker-compose.yml) runs a complete development environment: QueryTree
(built from source, on <http://localhost:54182>, with the visual builder on), MailHog for email
(<http://localhost:8025>), and SQL Server, PostgreSQL and MySQL to connect to. The PostgreSQL
container is loaded with a sample sales schema (customers, products, orders, order items).

```sh
docker compose up -d --build          # everything
docker compose up -d postgres mailhog # just the sample database and MailHog
```

| Service | From the host | From QueryTree in compose | Login |
|---|---|---|---|
| PostgreSQL (sample data) | `localhost:5432` | `postgres:5432` | `querytree` / `querytree`, database `querytree` |
| MySQL | `localhost:3306` | `mysql:3306` | `querytree` / `querytree`, database `querytree` |
| SQL Server | `localhost:1433` | `mssql:1433` | `sa` / `QueryTree!dev` |

The sample data is loaded only when the PostgreSQL volume is first created. To reload it, run
`docker compose down -v`. This deletes all the compose volumes, including QueryTree's data and the
other databases.

See the [development guide](dev.md) for working on QueryTree itself.
