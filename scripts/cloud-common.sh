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
AMS_API_LOG="$HOME/ams-api.log"
AMS_API_PID="$HOME/ams-api.pid"

PG_HOST=localhost
PG_PORT=5544
PG_USER=postgres
PG_DB=ams_modular
export PGPASSWORD=postgres

SUDO=""
if [ "$(id -u)" -ne 0 ]; then SUDO="sudo"; fi

# SchemaOrder (BuildingBlocks.Web/ModuleDependencyOrder.cs): shared, hr, inventory, suppliers,
# beneficiaries, kitchen, finance. "<DbContext>|<project that holds it and its design-time factory>".
MIGRATION_CONTEXTS=(
  "SharedDbContext|src/BuildingBlocks/BuildingBlocks.csproj"
  "HrDbContext|src/Modules/Hr/Hr.Infrastructure/Hr.Infrastructure.csproj"
  "InventoryDbContext|src/Modules/Inventory/Inventory.Infrastructure/Inventory.Infrastructure.csproj"
  "SuppliersDbContext|src/Modules/Suppliers/Suppliers.Infrastructure/Suppliers.Infrastructure.csproj"
  "BeneficiariesDbContext|src/Modules/Beneficiaries/Beneficiaries.Infrastructure/Beneficiaries.Infrastructure.csproj"
  "KitchenDbContext|src/Modules/Kitchen/Kitchen.Infrastructure/Kitchen.Infrastructure.csproj"
  "FinanceDbContext|src/Modules/Finance/Finance.Infrastructure/Finance.Infrastructure.csproj"
)

log() { printf '[%s] %s\n' "$(date +%H:%M:%S)" "$*"; }
die() { printf '[%s] ERROR: %s\n' "$(date +%H:%M:%S)" "$*" >&2; exit 1; }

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
