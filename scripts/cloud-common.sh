# shellcheck shell=bash
# Linux cloud container only. Not for local Windows.
#
# Shared helpers for the scripts/cloud-*.sh family (CLOUD-0A). Sourced, never executed directly.
# Values here mirror docker-compose.yml exactly (port 5544, database ams_modular, user/password
# postgres/postgres - a throwaway dev database, already committed there) so the hard-coded
# connection string in every IDesignTimeDbContextFactory keeps working unchanged.

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
AMS_ENV_FILE="$HOME/.ams-env"
AMS_API_URL="http://localhost:5280"
# R2-FIX-2 (E-5): exported, and only when unset, so the proof runners (fin8/fix6/rv6/finlib read AMS_API_LOG) work
# from a shell that sourced this file with no extra variables.
: "${AMS_API_LOG:=$HOME/ams-api.log}"; export AMS_API_LOG
AMS_API_PID="$HOME/ams-api.pid"
AMS_API_DLL="$REPO_ROOT/src/Api/bin/Debug/net11.0/Api.dll"

PG_HOST=localhost
PG_PORT=5544
PG_USER=postgres
PG_DB=ams_modular
: "${PGPASSWORD:=postgres}"; export PGPASSWORD

SUDO=""
if [ "$(id -u)" -ne 0 ]; then SUDO="sudo"; fi

# SchemaOrder (BuildingBlocks.Web/ModuleDependencyOrder.cs): shared, hr, inventory, suppliers,
# beneficiaries, kitchen, finance, notifications. "<DbContext>|<project that holds it and its design-time factory>".
MIGRATION_CONTEXTS=(
  "SharedDbContext|src/BuildingBlocks/BuildingBlocks.csproj"
  "HrDbContext|src/Modules/Hr/Hr.Infrastructure/Hr.Infrastructure.csproj"
  "InventoryDbContext|src/Modules/Inventory/Inventory.Infrastructure/Inventory.Infrastructure.csproj"
  "SuppliersDbContext|src/Modules/Suppliers/Suppliers.Infrastructure/Suppliers.Infrastructure.csproj"
  "BeneficiariesDbContext|src/Modules/Beneficiaries/Beneficiaries.Infrastructure/Beneficiaries.Infrastructure.csproj"
  "KitchenDbContext|src/Modules/Kitchen/Kitchen.Infrastructure/Kitchen.Infrastructure.csproj"
  "FinanceDbContext|src/Modules/Finance/Finance.Infrastructure/Finance.Infrastructure.csproj"
  "NotificationsDbContext|src/Modules/Notifications/Notifications.Infrastructure/Notifications.Infrastructure.csproj"
)

log() { printf '[%s] %s\n' "$(date +%H:%M:%S)" "$*"; }
die() { printf '[%s] ERROR: %s\n' "$(date +%H:%M:%S)" "$*" >&2; exit 1; }

stop_pidfile() { # stop_pidfile <pidfile>: stops `dotnet run` and the Api process it spawned
  local file="$1" pid
  [ -f "$file" ] || return 0
  pid="$(cat "$file")"
  if kill -0 "$pid" 2>/dev/null; then
    pkill -TERM -P "$pid" 2>/dev/null || true
    kill -TERM "$pid" 2>/dev/null || true
    for _ in $(seq 1 20); do kill -0 "$pid" 2>/dev/null || break; sleep 0.5; done
    kill -KILL "$pid" 2>/dev/null || true
    log "stopped process $pid ($file)"
  fi
  rm -f "$file"
}

# R2-FIX-2 (E-2/R5): the process serving :5280 - the pidfile's `dotnet run` first, else the :5280 listener's pid (never a
# bare `pgrep -f`, which can match another checkout's API). Empty when nothing runs.
api_running_pid() {
  if [ -f "$AMS_API_PID" ] && kill -0 "$(cat "$AMS_API_PID")" 2>/dev/null; then cat "$AMS_API_PID"; return 0; fi
  lsof -t -iTCP:5280 -sTCP:LISTEN 2>/dev/null | head -n 1 || true
}

# True when the API binary was rebuilt after <pid> started (the running API serves the old build).
api_older_than_build() {
  local pid="$1" elapsed started built
  [ -f "$AMS_API_DLL" ] || return 1
  elapsed="$(ps -o etimes= -p "$pid" 2>/dev/null | tr -d ' ')"
  [ -n "$elapsed" ] || return 1
  started=$(( $(date +%s) - elapsed ))
  built="$(stat -c %Y "$AMS_API_DLL")"
  [ "$built" -gt "$started" ]
}

# Stops the API <pid>: through the pidfile when it is that process, else the listener itself; waits for /health to drop.
stop_api_pid() {
  local pid="$1"
  if [ -f "$AMS_API_PID" ] && [ "$(cat "$AMS_API_PID")" = "$pid" ]; then
    stop_pidfile "$AMS_API_PID"
  else
    kill -TERM "$pid" 2>/dev/null || true
    for _ in $(seq 1 20); do kill -0 "$pid" 2>/dev/null || break; sleep 0.5; done
    kill -KILL "$pid" 2>/dev/null || true
    log "stopped process $pid (:5280 listener)"
  fi
  for _ in $(seq 1 40); do
    [ "$(curl -s -o /dev/null -w '%{http_code}' "$AMS_API_URL/health" || true)" = "200" ] || return 0
    sleep 0.5
  done
}

use_dotnet_path() {
  if [ -d "$HOME/.dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$HOME/.dotnet:$PATH"
  fi
  export PATH="$HOME/.dotnet/tools:$PATH"
  export DOTNET_CLI_TELEMETRY_OPTOUT=1
  export DOTNET_NOLOGO=1
}

# Loads $HOME/.ams-env (runtime config incl. the per-container JWT key) without tracing it.
load_ams_env() {
  [ -f "$AMS_ENV_FILE" ] || die "$AMS_ENV_FILE is missing - run scripts/cloud-setup.sh first."
  { set +x; } 2>/dev/null
  # shellcheck disable=SC1090
  source "$AMS_ENV_FILE"
}

require_secret_vars() {
  { set +x; } 2>/dev/null
  [ -n "${AMS_SEED_ADMIN_PASSWORD:-}" ] || die "AMS_SEED_ADMIN_PASSWORD is not set. Add it as an environment variable in the cloud environment settings."
  [ -n "${AMS_TEST_PASSWORD:-}" ] || die "AMS_TEST_PASSWORD is not set. Add it as an environment variable in the cloud environment settings."
  [ "$AMS_SEED_ADMIN_PASSWORD" != "$AMS_TEST_PASSWORD" ] || die "AMS_SEED_ADMIN_PASSWORD and AMS_TEST_PASSWORD must differ (password history rejects reusing the seed password on the forced change)."
}

psql_db() { # psql_db <database> [psql args...]
  local db="$1"; shift
  psql -h "$PG_HOST" -p "$PG_PORT" -U "$PG_USER" -d "$db" -v ON_ERROR_STOP=1 "$@"
}

# apply_migrations <database>: the repo's own fresh-database method (K1/K10, INV-FIX-7a/R5) - the
# design-time factories ignore any connection-string override, so scripts are generated with
# `migrations script --idempotent` (no live connection needed) and applied with psql to <database>.
apply_migrations() {
  local db="$1" entry ctx proj out
  local outdir; outdir="$(mktemp -d)"
  for entry in "${MIGRATION_CONTEXTS[@]}"; do
    ctx="${entry%%|*}"; proj="${entry##*|}"
    out="$outdir/mig_${ctx}.sql"
    log "migrations: $ctx -> $db"
    (cd "$REPO_ROOT" && dotnet ef migrations script --idempotent --no-build \
      --context "$ctx" --project "$proj" --startup-project "$proj" -o "$out") >/dev/null
    sed -i '1s/^\xEF\xBB\xBF//' "$out"   # a UTF-8 BOM (newer dotnet-ef) breaks psql - build-scripts.sh drops it too
    psql_db "$db" -q -f "$out" >/dev/null
  done
  rm -rf "$outdir"
}

# wait_http <url> <timeout-seconds>: waits for HTTP 200.
wait_http() {
  local url="$1" timeout="$2" i=0
  while [ "$i" -lt "$timeout" ]; do
    if [ "$(curl -s -o /dev/null -w '%{http_code}' "$url" || true)" = "200" ]; then
      return 0
    fi
    sleep 1; i=$((i + 1))
  done
  return 1
}
