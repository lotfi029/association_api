#!/usr/bin/env bash
# DEPLOY-API: roll back to earlier images, optionally restoring a pre-deploy dump. Asks for confirmation.
#   ./rollback.sh <prev-api-sha> [dump-file] [prev-web-sha]
#   - no dump: only the images change (the failed release ran no migration, or its migration is backward compatible).
#   - with a dump (e.g. backups/pre-<failed-sha>-<stamp>.dump): EVERYTHING WRITTEN SINCE THAT DUMP IS LOST.
#     1. api and web stopped; a safety dump of the current database (backups/pre-rollback-<stamp>.dump)
#     2. the dump restored into a NEW database ams_modular_restore_<stamp>; checks.sh runs on it - stop if it fails
#     3. rename: the live database becomes ams_modular_old_<stamp> (never dropped by this script), the restore
#        becomes the live name
#     4. migrate of the previous tag (re-asserts ams_app's grants); the previous api and web start
set -euo pipefail
# shellcheck source=deploy/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

API_TAG="${1:-}"; DUMP="${2:-}"; WEB_TAG="${3:-}"
[ -n "$API_TAG" ] || die "usage: ./rollback.sh <prev-api-sha> [dump-file] [prev-web-sha]"
[[ "$API_TAG" =~ ^[A-Za-z0-9._-]+$ ]] || die "bad api tag '$API_TAG'"
require_env_file
cd "$DEPLOY_DIR"
WEB_TAG="${WEB_TAG:-$(env_value WEB_IMAGE_TAG)}"
LIVE_DB="$(pg_db)"
STAMP="$(date -u +%Y%m%d_%H%M%S)"
backup_dir="$(env_value BACKUP_DIR)"

if [ -n "$DUMP" ]; then
  case "$DUMP" in /*) ;; *) [ -f "$DUMP" ] || DUMP="$backup_dir/$DUMP" ;; esac
  [ -s "$DUMP" ] || die "dump $DUMP not found or empty"
  case "$(cd "$(dirname "$DUMP")" && pwd)" in "$(cd "$backup_dir" && pwd)") ;; *) die "the dump must be in BACKUP_DIR ($backup_dir)" ;; esac
fi

echo "Rollback plan:"
echo "  images   -> api=$API_TAG web=$WEB_TAG (now api=$(env_value IMAGE_TAG) web=$(env_value WEB_IMAGE_TAG))"
if [ -n "$DUMP" ]; then
  echo "  database -> restore $(basename "$DUMP") into $LIVE_DB"
  echo "              the current $LIVE_DB is kept as ${LIVE_DB}_old_$STAMP"
  echo "              EVERYTHING WRITTEN SINCE THAT DUMP IS LOST from the live database"
else
  echo "  database -> unchanged"
fi
read -r -p "Type 'yes' to continue: " answer
[ "$answer" = "yes" ] || die "aborted - nothing changed"

export IMAGE_TAG="$API_TAG" WEB_IMAGE_TAG="$WEB_TAG"
dc up -d db
wait_db_healthy

if [ -n "$DUMP" ]; then
  RESTORE_DB="${LIVE_DB}_restore_$STAMP"; OLD_DB="${LIVE_DB}_old_$STAMP"
  log "stopping api and web"
  dc stop api web
  log "safety dump of the current database"
  backup_now "pre-rollback" || die "safety dump failed - nothing changed"

  log "restoring $(basename "$DUMP") into $RESTORE_DB"
  db_psql postgres -q -c "CREATE DATABASE \"$RESTORE_DB\""
  dc exec -T db pg_restore -U "$(pg_user)" -d "$RESTORE_DB" --no-owner --exit-on-error < "$DUMP" \
    || die "pg_restore failed - $RESTORE_DB left for inspection; $LIVE_DB untouched (start the api again: ./deploy.sh --no-pull $(env_value IMAGE_TAG))"
  "$DEPLOY_DIR/checks.sh" "$RESTORE_DB" || die "checks failed on $RESTORE_DB - $LIVE_DB untouched"

  log "renaming: $LIVE_DB -> $OLD_DB, $RESTORE_DB -> $LIVE_DB"
  db_psql postgres -q <<SQL
SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '$LIVE_DB' AND pid <> pg_backend_pid();
ALTER DATABASE "$LIVE_DB" RENAME TO "$OLD_DB";
ALTER DATABASE "$RESTORE_DB" RENAME TO "$LIVE_DB";
SQL
fi

log "migrate (previous tag: grants, idempotent scripts)"
dc run --rm migrate || die "migrate of $API_TAG failed"
set_env_value IMAGE_TAG "$API_TAG"
set_env_value WEB_IMAGE_TAG "$WEB_TAG"
printf '%s ROLLBACK api=%s web=%s dump=%s\n' "$(date -u +%FT%TZ)" "$API_TAG" "$WEB_TAG" "${DUMP:-none}" >> "$DEPLOY_DIR/.deploy-history"

dc up -d --no-deps api
wait_api_ready
dc up -d --no-deps web backup
"$DEPLOY_DIR/checks.sh"
log "rolled back to api=$API_TAG web=$WEB_TAG${DUMP:+ with $(basename "$DUMP")}"
[ -z "$DUMP" ] || log "the pre-rollback database is kept as ${LIVE_DB}_old_$STAMP - drop it by hand once you no longer need it"
