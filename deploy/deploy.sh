#!/usr/bin/env bash
# DEPLOY-API: deploy (or update) the stack, on the VPS, from /opt/ams.
#   ./deploy.sh <api-sha> [web-sha]          explicit git SHAs (the CI image tags), never "latest" in production
#   ./deploy.sh --no-pull <api-sha> [...]    use images already on this host (local testing only)
# In order, stopping at the first failure:
#   1. pull the images                       4. start api; wait for /health/ready
#   2. db up and healthy; pg_dump ALWAYS     5. start web and backup
#      (backups/pre-<sha>-<stamp>.dump)      6. checks.sh (counts + the three money checks)
#   3. migrate (bootstrap, 7 scripts, grants)
# The tags are written to .env (IMAGE_TAG / WEB_IMAGE_TAG) only after migrate succeeded; the previous ones are
# appended to .deploy-history for rollback.sh.
set -euo pipefail
# shellcheck source=deploy/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

PULL=1
if [ "${1:-}" = "--no-pull" ]; then PULL=0; shift; fi
API_TAG="${1:-}"; WEB_TAG="${2:-}"
[ -n "$API_TAG" ] || die "usage: ./deploy.sh [--no-pull] <api-sha> [web-sha]"
[[ "$API_TAG" =~ ^[A-Za-z0-9._-]+$ ]] || die "bad api tag '$API_TAG'"
[ -z "$WEB_TAG" ] || [[ "$WEB_TAG" =~ ^[A-Za-z0-9._-]+$ ]] || die "bad web tag '$WEB_TAG'"

require_env_file
cd "$DEPLOY_DIR"
PREV_API="$(env_value IMAGE_TAG)"; PREV_WEB="$(env_value WEB_IMAGE_TAG)"
WEB_TAG="${WEB_TAG:-$PREV_WEB}"
backup_dir="$(env_value BACKUP_DIR)"
[ -d "$backup_dir" ] || die "BACKUP_DIR $backup_dir does not exist - mkdir -p it (owned by the deploy user)"

export IMAGE_TAG="$API_TAG" WEB_IMAGE_TAG="$WEB_TAG"   # this run only; .env is updated after migrate
log "deploying api=$API_TAG web=$WEB_TAG (was api=${PREV_API:-none} web=${PREV_WEB:-none})"

if [ "$PULL" -eq 1 ]; then
  log "1/6 pull"
  dc pull --quiet db migrate api web backup
else
  log "1/6 pull skipped (--no-pull)"
fi

log "2/6 db + pre-migration dump"
dc up -d db
wait_db_healthy
backup_now "pre-$API_TAG" || die "pre-migration backup failed - nothing was migrated"

log "3/6 migrate"
dc run --rm migrate || die "migrate failed - the database is unchanged by the failing script; the api was not restarted. Fix, then re-run, or ./rollback.sh ${PREV_API:-<prev-sha>}"

set_env_value IMAGE_TAG "$API_TAG"
set_env_value WEB_IMAGE_TAG "$WEB_TAG"
printf '%s api=%s web=%s (from api=%s web=%s)\n' "$(date -u +%FT%TZ)" "$API_TAG" "$WEB_TAG" "${PREV_API:-none}" "${PREV_WEB:-none}" >> "$DEPLOY_DIR/.deploy-history"

log "4/6 api"
dc up -d --no-deps api
wait_api_ready

log "5/6 web + backup"
dc up -d --no-deps web backup

log "6/6 checks"
"$DEPLOY_DIR/checks.sh"
dc ps
log "deployed api=$API_TAG web=$WEB_TAG"
