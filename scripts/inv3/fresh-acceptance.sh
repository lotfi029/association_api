#!/usr/bin/env bash
# Linux cloud container only. INV3 P7: the acceptance run on an empty database.
# Creates ams_modular_fresh, applies every context's idempotent script in SchemaOrder (apply_migrations), boots a second
# API on :5281 against it, seeds the kproof users, runs the INV3 proof suite (masters engine docs lending reports), lists
# \dt inv.*, then (KV2-KZ) the kv2 proof suite and the role-claim counts, then stops the instance and drops the database.
# Touches nothing in ams_modular.
set -euo pipefail
# shellcheck source=scripts/cloud-common.sh
source "$(dirname "${BASH_SOURCE[0]}")/../cloud-common.sh"
cd "$REPO_ROOT"
require_secret_vars
use_dotnet_path
load_ams_env

FRESH_DB=ams_modular_fresh
FRESH_URL=http://localhost:5281
FRESH_LOG="$HOME/ams-api-fresh.log"
FRESH_PID="$HOME/ams-api-fresh.pid"
RUNNERS="${INV3_RUNNERS:-masters engine docs lending reports}"
KV2_RUNNERS="${KV2_RUNNERS:-k3 k4 k5 k6 k7 k8 k9 k10}"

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
  [ "${INV3_KEEP_FRESH:-0}" = 1 ] || { psql_db postgres -q -c "DROP DATABASE IF EXISTS $FRESH_DB WITH (FORCE)" && log "$FRESH_DB dropped"; }
}
trap cleanup EXIT

psql_db postgres -q -c "DROP DATABASE IF EXISTS $FRESH_DB WITH (FORCE)"
psql_db postgres -q -c "CREATE DATABASE $FRESH_DB TEMPLATE template0 ENCODING 'UTF8'"
apply_migrations "$FRESH_DB"
log "inv tables on $FRESH_DB: $(psql_db "$FRESH_DB" -Atc "select count(*) from pg_tables where schemaname='inv'")"
log "kit tables on $FRESH_DB: $(psql_db "$FRESH_DB" -Atc "select count(*) from pg_tables where schemaname='kit'") (KV2: 37); KV2 history: $(psql_db "$FRESH_DB" -Atc "select string_agg(substr(\"MigrationId\", 16), ',') from \"__EFMigrationsHistory\" where \"MigrationId\" like '%KV2%'")"
log "$(psql_db "$FRESH_DB" -Atc "select string_agg(tablename, ' ' order by tablename) from pg_tables where schemaname='inv'")"

log "booting fresh instance on $FRESH_URL"
ASPNETCORE_URLS="$FRESH_URL" \
ConnectionStrings__DefaultConnection="Host=$PG_HOST;Port=$PG_PORT;Database=$FRESH_DB;Username=$PG_USER;Password=postgres" \
  nohup dotnet run --project src/Api --no-build --no-launch-profile >"$FRESH_LOG" 2>&1 &
echo $! >"$FRESH_PID"
wait_http "$FRESH_URL/health" 120 || die "fresh instance not healthy after 120 s - see $FRESH_LOG"
log "fresh /health = 200"

AMS_API_URL="$FRESH_URL" node scripts/kproof/seed-users.mjs
# shellcheck disable=SC2086
AMS_API_URL="$FRESH_URL" AMS_KPROOF_DB="$FRESH_DB" AMS_KPROOF_CONFIRM="$FRESH_DB" node scripts/kproof/inv3/run.mjs $RUNNERS
# shellcheck disable=SC2086
AMS_API_URL="$FRESH_URL" AMS_KPROOF_DB="$FRESH_DB" AMS_KPROOF_CONFIRM="$FRESH_DB" node scripts/kproof/kv2/run.mjs $KV2_RUNNERS
log "role claims on $FRESH_DB: $(psql_db "$FRESH_DB" -Atc "select string_agg(r.\"Name\" || ' ' || n, ', ' order by r.\"Name\") from (select \"RoleId\", count(*) n from hr.\"AspNetRoleClaims\" group by 1) c join hr.\"AspNetRoles\" r on r.\"Id\" = c.\"RoleId\"")"
log "fresh acceptance OK"
