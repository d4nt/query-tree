#!/usr/bin/env bash
# Real-database matrix: starts the SQL Server, PostgreSQL and MySQL services from
# docker-compose.yml, makes sure each has the sample sales schema (docker/seed/), then runs
# the live API tests (ApiTests/RealDatabaseMatrixApiTests.cs) against all three.
#
# Usage (from anywhere):
#   docker/live-db-tests.sh            # all three databases
#   docker/live-db-tests.sh mysql      # only some: sqlserver, postgresql, mysql (comma list)
#   docker/live-db-tests.sh all --down # stop and remove the database containers afterwards
#
# The PostgreSQL and MySQL seeds only run when their data volumes are first created;
# `docker compose down -v` drops the volumes so the next run re-seeds. The SQL Server seed is
# applied by this script every time (it does nothing when the tables are already there).
set -euo pipefail

cd "$(dirname "$0")/.."

DATABASES="${1:-all}"
DOWN="${2:-}"
MSSQL_PASSWORD='QueryTree!dev'
SERVICES=(mssql postgres mysql)

DOTNET="$(command -v dotnet || true)"
if [ -z "$DOTNET" ] && [ -x "$HOME/.dotnet/dotnet" ]; then DOTNET="$HOME/.dotnet/dotnet"; fi
if [ -z "$DOTNET" ]; then echo "dotnet (SDK 10) not found" >&2; exit 1; fi

wait_for() { # name, command...
  local name="$1"; shift
  for _ in $(seq 1 90); do
    if "$@" >/dev/null 2>&1; then echo "$name is ready"; return 0; fi
    sleep 2
  done
  echo "$name did not become ready in 3 minutes" >&2
  docker compose logs --tail 50 "$name" >&2 || true
  return 1
}

echo "Starting ${SERVICES[*]}..."
docker compose up -d "${SERVICES[@]}"

wait_for postgres docker compose exec -T postgres \
  psql -U querytree -d querytree -tAc "SELECT 1 FROM orders LIMIT 1"
# 127.0.0.1 so the check reaches the final server, not the one the image runs during init
wait_for mysql docker compose exec -T mysql \
  mysql -h 127.0.0.1 -uquerytree -pquerytree querytree -e "SELECT 1 FROM orders LIMIT 1"
wait_for mssql docker compose exec -T mssql \
  /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_PASSWORD" -Q "SELECT 1"

echo "Seeding SQL Server (no-op if already seeded)..."
docker compose exec -T mssql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_PASSWORD" \
  -b -i /seed/01-sample-sales.sql

status=0
QUERYTREE_LIVE_DB_TESTS="$DATABASES" "$DOTNET" test ./ApiTests/ApiTests.csproj \
  --filter "Category=LiveDatabase" || status=$?

if [ "$DOWN" = "--down" ]; then
  echo "Removing ${SERVICES[*]}..."
  docker compose rm -sf "${SERVICES[@]}"
fi

exit $status
