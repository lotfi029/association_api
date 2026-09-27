#!/usr/bin/env bash
# Linux cloud container only. Not for local Windows.
#
# CLOUD-0A: stops the API started by scripts/cloud-setup.sh. Postgres keeps running unless --db is
# passed (docker compose stop, or pg_ctlcluster stop for the apt fallback). Never deletes data.
set -euo pipefail

# shellcheck source=scripts/cloud-common.sh
source "$(dirname "${BASH_SOURCE[0]}")/cloud-common.sh"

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
