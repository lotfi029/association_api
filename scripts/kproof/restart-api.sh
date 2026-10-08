#!/usr/bin/env bash
# Linux cloud container only. Not for local Windows.
#
# LOAN-DELIVERY (ld1 5): restarts one API instance so a proof can watch a boot-time seeder run again.
#   restart-api.sh <url> <database> <logfile> <pidfile>
# Stops the instance recorded in <pidfile> (or the <url> port's listener), starts `dotnet run --no-build` against
# <database> on <url>, APPENDS its console output to <logfile> (so every boot's lines stay for quoting), writes the new
# pid to <pidfile> and waits for /health = 200. Secrets come from $HOME/.ams-env (load_ams_env), never from arguments.
set -euo pipefail

# shellcheck source=scripts/cloud-common.sh
source "$(dirname "${BASH_SOURCE[0]}")/../cloud-common.sh"
cd "$REPO_ROOT"
use_dotnet_path
load_ams_env

url="$1"; db="$2"; logfile="$3"; pidfile="$4"
port="${url##*:}"

if [ -f "$pidfile" ]; then
  stop_pidfile "$pidfile"
fi
listener="$(lsof -t -iTCP:"$port" -sTCP:LISTEN 2>/dev/null | head -n 1 || true)"
if [ -n "$listener" ]; then
  kill -TERM "$listener" 2>/dev/null || true
  for _ in $(seq 1 20); do kill -0 "$listener" 2>/dev/null || break; sleep 0.5; done
  kill -KILL "$listener" 2>/dev/null || true
fi
for _ in $(seq 1 40); do
  [ "$(curl -s -o /dev/null -w '%{http_code}' "$url/health" || true)" = "200" ] || break
  sleep 0.5
done

log "restart-api: booting $url against $db (log appended to $logfile)"
ASPNETCORE_URLS="$url" \
ConnectionStrings__DefaultConnection="Host=$PG_HOST;Port=$PG_PORT;Database=$db;Username=$PG_USER;Password=postgres" \
  nohup dotnet run --project src/Api --no-build --no-launch-profile >>"$logfile" 2>&1 &
echo $! >"$pidfile"
wait_http "$url/health" 120 || die "API on $url not healthy after 120 s - see $logfile"
log "restart-api: $url healthy"
