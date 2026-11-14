#!/usr/bin/env bash
# KV2-K5: boots a second API instance under ASPNETCORE_ENVIRONMENT=Production on :5291 (background loops off, uploads in a
# temp dir), prints the HTTP status of POST <path> for the given token, and stops it.  Linux cloud container only.
#   prod-probe.sh <path> <token>
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/../../cloud-common.sh"
cd "$REPO_ROOT"
use_dotnet_path
load_ams_env
path="$1"; token="$2"; url="http://localhost:5291"; log=/tmp/kv2-prod-probe.log
tmp="$(mktemp -d)"
ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_URLS="$url" BackgroundLoops__Enabled=false FileStorage__RootPath="$tmp" \
ConnectionStrings__DefaultConnection="Host=$PG_HOST;Port=$PG_PORT;Database=${AMS_KPROOF_DB:-ams_modular};Username=$PG_USER;Password=postgres" \
  nohup dotnet run --project src/Api --no-build --no-launch-profile >"$log" 2>&1 &
pid=$!
trap 'kill -TERM $pid 2>/dev/null || true; wait $pid 2>/dev/null || true; rm -rf "$tmp"' EXIT
wait_http "$url/health" 120 >/dev/null 2>&1 || { echo "BOOT_FAILED"; tail -20 "$log" >&2; exit 1; }
curl -s -o /dev/null -w '%{http_code}' -X POST -H "Authorization: Bearer $token" "$url$path"
