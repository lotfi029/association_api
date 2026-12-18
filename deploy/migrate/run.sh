#!/bin/sh
# DEPLOY-API: the one-shot migrate step. Applies, in order, each with
#   psql -v ON_ERROR_STOP=1 --single-transaction
#   1. 00-bootstrap.sql   the ams_app role and default privileges
#   2. sql/NN-<Context>.sql  the 7 idempotent EF scripts, in MIGRATION_CONTEXTS order (one transaction per context)
#   3. 99-grants.sql       schema USAGE + row privileges for ams_app, ledgers insert-only
# Exits non-zero on the first failure; nothing after it runs. Needs PGHOST, PGUSER, PGPASSWORD, PGDATABASE (the
# superuser) and DB_APP_PASSWORD. Never prints a password.
# BusyBox ash (postgres:17-alpine) supports pipefail.
# shellcheck disable=SC3040
set -euo pipefail

: "${PGHOST:?PGHOST is not set}"
: "${PGUSER:?PGUSER is not set}"
: "${PGPASSWORD:?PGPASSWORD is not set}"
: "${PGDATABASE:?PGDATABASE is not set}"
: "${DB_APP_PASSWORD:?DB_APP_PASSWORD is not set}"
export PGHOST PGUSER PGPASSWORD PGDATABASE
# NOTICEs ("relation already exists, skipping") are expected on every idempotent re-run; warnings and errors still show.
export PGOPTIONS="-c client_min_messages=warning"
DIR="$(cd "$(dirname "$0")" && pwd)"

log() { printf '[migrate %s] %s\n' "$(date -u +%H:%M:%S)" "$*"; }

i=0
until pg_isready -q; do
  i=$((i + 1))
  [ "$i" -le "${MIGRATE_WAIT_SECONDS:-90}" ] || { log "ERROR: database $PGHOST not ready"; exit 1; }
  sleep 1
done

apply() { # apply <file> [psql args...]
  f="$1"; shift
  log "applying $(basename "$f")"
  if ! psql -X -q -v ON_ERROR_STOP=1 --single-transaction "$@" -f "$f" >/dev/null; then
    log "ERROR: $(basename "$f") failed - stopped, nothing after it was applied"
    exit 1
  fi
}

history_count() {
  if [ "$(psql -X -At -c "SELECT to_regclass('public.\"__EFMigrationsHistory\"') IS NOT NULL")" = "t" ]; then
    psql -X -At -c 'SELECT count(*) FROM public."__EFMigrationsHistory"'
  else
    echo 0
  fi
}

# KV2-K0 (V1): the data-reset migrations. INV3_P1_Reset truncates every inv table and KV2Reset every transactional kit
# table, on whatever database they run. Refuse to apply either while it is still pending unless the operator set
# AMS_ALLOW_DATA_RESET=1 for this one deploy (association_docs operations/release-history/kv2-release-runbook.md). Applied already = no-op, no variable needed.
# Production without kitchens: PNKProductionWithoutKitchens (Kitchen) drops every kitchen row but the deletion log.
RESET_MIGRATIONS="INV3_P1_Reset KV2Reset PNKProductionWithoutKitchens"
pending_resets() {
  hist_exists="$(psql -X -At -c "SELECT to_regclass('public.\"__EFMigrationsHistory\"') IS NOT NULL")"
  for m in $RESET_MIGRATIONS; do
    grep -qE "'[0-9]{14}_${m}'" "$DIR"/sql/[0-9][0-9]-*.sql 2>/dev/null || continue
    if [ "$hist_exists" = "t" ]; then
      n="$(psql -X -At -c "SELECT count(*) FROM public.\"__EFMigrationsHistory\" WHERE \"MigrationId\" LIKE '%\\_${m}'")"
      [ "$n" = "0" ] || continue
    fi
    printf '%s ' "$m"
  done
}
pending="$(pending_resets)"
if [ -n "$pending" ]; then
  if [ "${AMS_ALLOW_DATA_RESET:-}" = "1" ]; then
    log "WARNING: applying data-reset migrations ($pending) - AMS_ALLOW_DATA_RESET=1 is set; unset it after this deploy"
  else
    log "ERROR: data-reset migrations pending ($pending) - they delete inventory/kitchen data. Take a pg_dump, count the"
    log "       kit rows, then re-run with AMS_ALLOW_DATA_RESET=1 for this one deploy (association_docs operations/release-history/kv2-release-runbook.md)"
    exit 1
  fi
fi

before="$(history_count)"
apply "$DIR/00-bootstrap.sql" -v app_password="$DB_APP_PASSWORD"
count=0
for f in "$DIR"/sql/[0-9][0-9]-*.sql; do
  [ -f "$f" ] || { log "ERROR: no migration scripts in $DIR/sql"; exit 1; }
  apply "$f"
  count=$((count + 1))
done
[ "$count" -eq 7 ] || { log "ERROR: expected 7 migration scripts, found $count"; exit 1; }
apply "$DIR/99-grants.sql"
after="$(history_count)"
log "done: $count scripts, migrations applied $before -> $after ($((after - before)) new)"
