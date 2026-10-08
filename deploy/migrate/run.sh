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
