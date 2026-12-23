#!/usr/bin/env bash
# Real-database matrix: starts the SQL Server, PostgreSQL and MySQL services from
# docker-compose.yml (plus the SSH bastion when SSH targets are selected), makes sure each
# database has the sample sales schema (docker/seed/), then runs the live API tests
# (ApiTests/RealDatabaseMatrixApiTests.cs, ApiTests/LegacySqlServerUpgradeApiTests.cs: a
# legacy QueryTree database upgraded on the SQL Server data store, and
# ApiTests/SqlServerDataStoreApiTests.cs: a new install on an empty SQL Server data store).
#
# Usage (from anywhere):
#   docker/live-db-tests.sh                    # everything: 3 databases direct + SSH targets
#   docker/live-db-tests.sh direct             # the three databases, no SSH
#   docker/live-db-tests.sh mysql,postgresql-ssh  # only some (comma list, see below)
#   docker/live-db-tests.sh sqlserver-legacy   # only the legacy upgrade on SQL Server
#   docker/live-db-tests.sh sqlserver-datastore  # only a new install on the SQL Server data store
#   docker/live-db-tests.sh snowflake          # only a real Snowflake account (no containers)
#   docker/live-db-tests.sh all --down         # stop and remove the containers afterwards
#
# Targets: all, direct, ssh, a database (sqlserver, postgresql, mysql: direct connection),
# <database>-ssh (postgresql/mysql through the bastion, password and key auth) or one of
# <database>-ssh-password / <database>-ssh-key, sqlserver-legacy (the legacy upgrade on the SQL
# Server data store) or sqlserver-datastore (a new install on it); both also run by all and sqlserver.
# snowflake runs on a real account named by QUERYTREE_SNOWFLAKE_* environment variables and seeded
# by hand with docker/seed/snowflake/ (docs/dev.md); it is skipped, also in all, when they aren't set.
#
# The PostgreSQL and MySQL seeds run when their data volumes are first created; this script
# applies them itself when the tables are missing (e.g. a volume made before the seed existed).
# The SQL Server seed is applied every time (it does nothing when the tables are already there).
set -euo pipefail

cd "$(dirname "$0")/.."

# Git Bash on Windows rewrites /container/paths in arguments; docker needs them as written.
export MSYS_NO_PATHCONV=1

TARGETS="${1:-all}"
DOWN="${2:-}"
MSSQL_PASSWORD='QueryTree!dev'
SERVICES=(mssql postgres mysql)

USE_SSH=false
USE_CONTAINERS=false  # snowflake alone needs none
IFS=',' read -ra tokens <<< "$TARGETS"
for t in "${tokens[@]}"; do
  t="$(echo "$t" | tr -d '[:space:]' | tr '[:upper:]' '[:lower:]')"
  case "$t" in ''|snowflake) ;; *) USE_CONTAINERS=true ;; esac
  case "$t" in
    1|true|all|ssh|*-ssh|*-ssh-password|*-ssh-key) USE_SSH=true ;;
  esac
done

DOTNET="$(command -v dotnet || true)"
if [ -z "$DOTNET" ] && [ -x "$HOME/.dotnet/dotnet" ]; then DOTNET="$HOME/.dotnet/dotnet"; fi
if [ -z "$DOTNET" ]; then echo "dotnet (SDK 10) not found" >&2; exit 1; fi

run_tests() {
  QUERYTREE_LIVE_DB_TESTS="$TARGETS" "$DOTNET" test ./ApiTests/ApiTests.csproj --filter "Category=LiveDatabase"
}

if [ "$USE_CONTAINERS" = false ]; then
  run_tests
  exit
fi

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

if [ "$USE_SSH" = true ]; then
  SERVICES+=(ssh-bastion)
  sh docker/ssh-bastion/gen-keys.sh >/dev/null  # throwaway key for the bastion's key user (keeps an existing one)
fi

echo "Starting ${SERVICES[*]}..."
docker compose --profile ssh up -d --build "${SERVICES[@]}"

# 127.0.0.1 so the checks reach the final server, not the one the images run during init
psql_() { docker compose exec -T postgres psql -h 127.0.0.1 -U querytree -d querytree -v ON_ERROR_STOP=1 "$@"; }
mysql_() { docker compose exec -T mysql mysql -h 127.0.0.1 -uquerytree -pquerytree querytree "$@"; }

wait_for postgres psql_ -tAc "SELECT 1"
if ! psql_ -tAc "SELECT 1 FROM orders LIMIT 1" >/dev/null 2>&1; then
  echo "Seeding PostgreSQL (its volume predates the seed)..."
  psql_ -q -f /docker-entrypoint-initdb.d/01-sample-sales.sql
fi
wait_for mysql mysql_ -e "SELECT 1"
if ! mysql_ -e "SELECT 1 FROM orders LIMIT 1" >/dev/null 2>&1; then
  echo "Seeding MySQL (its volume predates the seed)..."
  docker compose exec -T mysql sh -c \
    'mysql -h 127.0.0.1 -uquerytree -pquerytree querytree < /docker-entrypoint-initdb.d/01-sample-sales.sql'
fi
wait_for mssql docker compose exec -T mssql \
  /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_PASSWORD" -Q "SELECT 1"

echo "Seeding SQL Server (no-op if already seeded)..."
docker compose exec -T mssql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_PASSWORD" \
  -b -i /seed/01-sample-sales.sql

if [ "$USE_SSH" = true ]; then
  wait_for ssh-bastion docker compose exec -T ssh-bastion pgrep sshd
  # The container installs the key user's public key when it starts: restart it if the key
  # was generated after that.
  if ! docker compose exec -T ssh-bastion test -s /home/tunnelkey/.ssh/authorized_keys; then
    docker compose restart ssh-bastion
    wait_for ssh-bastion docker compose exec -T ssh-bastion test -s /home/tunnelkey/.ssh/authorized_keys
  fi
fi

status=0
run_tests || status=$?

if [ "$DOWN" = "--down" ]; then
  echo "Removing ${SERVICES[*]}..."
  docker compose --profile ssh rm -sf "${SERVICES[@]}"
fi

exit $status
