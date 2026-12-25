#!/usr/bin/env bash
# Linux cloud container only. Not for local Windows.
#
# CLOUD-0A fresh-database bring-up (K1/K10 method): create ams_modular_fresh, apply the six
# idempotent migration scripts, boot a second API instance on :5281 with the connection-string env
# override, check /health = 200 and the catalog count in deploy/migrate/expect.env, then stop it and drop ams_modular_fresh.
# Touches nothing in ams_modular. Needs scripts/cloud-setup.sh to have run (SDK, build, env).
set -euo pipefail

# shellcheck source=scripts/cloud-common.sh
source "$(dirname "${BASH_SOURCE[0]}")/cloud-common.sh"
cd "$REPO_ROOT"
require_secret_vars
use_dotnet_path
load_ams_env

EXPECT_CATALOG="$(grep -oP '^EXPECT_CATALOG=\K[0-9]+' deploy/migrate/expect.env)" || die "no EXPECT_CATALOG in deploy/migrate/expect.env"
FRESH_DB=ams_modular_fresh
FRESH_URL=http://localhost:5281
FRESH_LOG="$HOME/ams-api-fresh.log"
FRESH_PID="$HOME/ams-api-fresh.pid"

cleanup() {
  if [ -f "$FRESH_PID" ]; then
    pid="$(cat "$FRESH_PID")"
    pkill -TERM -P "$pid" 2>/dev/null || true
    kill -TERM "$pid" 2>/dev/null || true
    for _ in $(seq 1 20); do kill -0 "$pid" 2>/dev/null || break; sleep 0.5; done
    kill -KILL "$pid" 2>/dev/null || true
    rm -f "$FRESH_PID"
    log "fresh instance stopped"
  fi
  psql_db postgres -q -c "DROP DATABASE IF EXISTS $FRESH_DB WITH (FORCE)" && log "$FRESH_DB dropped"
}
trap cleanup EXIT

psql_db postgres -q -c "DROP DATABASE IF EXISTS $FRESH_DB WITH (FORCE)"
psql_db postgres -q -c "CREATE DATABASE $FRESH_DB"
apply_migrations "$FRESH_DB"

log "booting fresh instance on $FRESH_URL"
ASPNETCORE_URLS="$FRESH_URL" \
ConnectionStrings__DefaultConnection="Host=$PG_HOST;Port=$PG_PORT;Database=$FRESH_DB;Username=$PG_USER;Password=postgres" \
BackgroundLoops__Enabled=false \
  nohup dotnet run --project src/Api --no-build --no-launch-profile >"$FRESH_LOG" 2>&1 &
echo $! >"$FRESH_PID"
wait_http "$FRESH_URL/health" 120 || die "fresh instance not healthy after 120 s - see $FRESH_LOG"
log "fresh /health = 200"

AMS_API_URL="$FRESH_URL" node --input-type=module -e "
  import { call, fail, log, loginAdmin, run } from '$REPO_ROOT/scripts/lib/ams-client.mjs';
  run(async () => {
    const token = await loginAdmin();
    const catalog = await call('GET', '/api/permissions/catalog', { token });
    log('fresh catalog count = ' + catalog.length);
    if (catalog.length !== $EXPECT_CATALOG) fail('fresh catalog count ' + catalog.length + ' != $EXPECT_CATALOG');
  });
"
role_sets() {
  psql_db "$1" -tAc "SELECT r.\"Name\" || ':' || c.\"ClaimValue\" FROM hr.\"AspNetRoleClaims\" c
    JOIN hr.\"AspNetRoles\" r ON r.\"Id\" = c.\"RoleId\" WHERE c.\"ClaimType\" = 'permissions' ORDER BY 1"
}
if diff <(role_sets "$PG_DB") <(role_sets "$FRESH_DB") >/dev/null; then
  log "role permission sets: dev = fresh ($(role_sets "$FRESH_DB" | wc -l) role claims)"
else
  diff <(role_sets "$PG_DB") <(role_sets "$FRESH_DB") | head -20 >&2
  die "role permission sets differ between $PG_DB and $FRESH_DB"
fi
log "fresh-database bring-up OK"
