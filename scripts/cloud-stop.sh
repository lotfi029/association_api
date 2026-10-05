#!/usr/bin/env bash
# Linux cloud container only. Not for local Windows.
#
# CLOUD-0A: stops the API started by scripts/cloud-setup.sh. Postgres keeps running unless --db is
# passed (docker compose stop, or pg_ctlcluster stop for the apt fallback). Never deletes data.
set -euo pipefail

# shellcheck source=scripts/cloud-common.sh
source "$(dirname "${BASH_SOURCE[0]}")/cloud-common.sh"

stop_pidfile "$AMS_API_PID"

if [ "${1:-}" = "--db" ]; then
  mode="$(cat "$HOME/.ams-pg-mode" 2>/dev/null || echo unknown)"
  case "$mode" in
    docker) docker compose -f "$REPO_ROOT/docker-compose.yml" stop ;;
    apt-*) $SUDO pg_ctlcluster "${mode#apt-}" ams stop ;;
    *) log "unknown postgres mode '$mode' - left running" ;;
  esac
  log "postgres stopped ($mode)"
fi
