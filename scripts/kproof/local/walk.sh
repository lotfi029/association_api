#!/usr/bin/env bash
# walk.sh <web checkout> <port> <proof...>: browser proofs (e2e/cloud) of a built web app against the throwaway API, one after
# another. Screenshots and output go to $AMS_PROOF_OUT/walk. AMS_CHROMIUM_PATH picks the browser.
. "$(dirname "${BASH_SOURCE[0]}")/common.sh"
web="$(cd "$1" && pwd)"; port=$2; shift 2
out="$AMS_PROOF_OUT/walk"; mkdir -p "$out/shots"
AMS_UPSTREAM=$AMS_API_URL node "$(node_path "$HERE/serve.mjs")" "$(node_path "$web/dist/association_web/browser")" "$port" > "$out/serve.log" 2>&1 & server=$!
trap 'kill $server 2>/dev/null' EXIT
sleep 2
export AMS_API_URL=http://localhost:$port AMS_WEB_URL=http://localhost:$port AMS_API_DIR="$(node_path "$ROOT")"
cd "$web"; failed=0
for p in "$@"; do
  s=$SECONDS
  timeout 900 node --import "$SHIM" "e2e/cloud/$p.mjs" "$(node_path "$out/shots")" > "$out/$p.txt" 2>&1; code=$?
  [ $code = 0 ] || failed=1
  echo "$p exit $code, $(grep -c ' ok ' "$out/$p.txt") ok, $((SECONDS - s))s"
  grep '\] FAIL' "$out/$p.txt" | cut -c1-300
done
exit $failed
