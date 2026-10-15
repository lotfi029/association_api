#!/usr/bin/env bash
# KXF (F8): runs the kx proofs against BOTH proof databases (R8), each through its own API:
#   ams_kx_fresh   - API on :5282, log /root/ams-kx-fresh.log
#   ams_kx_upgrade - API on :5281, log /root/ams-kx-upgrade.log
# Usage: bash scripts/kproof/kx-both.sh --tag <label> [runner...]   (default runner: kx)
# Output per database goes to $KX_BOTH_OUT (default /tmp/claude-0)/kx-<tag>-<db>.log; the PASS/FAIL lines are echoed.
# Needs: the cloud env (scripts/cloud-common.sh load_ams_env) and the proof databases' kproof password: ~/.kx-test-pw when
# it exists (the password the KX proof databases were seeded with - it wins over an AMS_TEST_PASSWORD in the environment,
# which belongs to the dev database), else AMS_TEST_PASSWORD. Exit status: non-zero when either database has a failure.
set -uo pipefail
tag=""
runners=()
while [[ $# -gt 0 ]]; do
  case "$1" in
    --tag) tag="$2"; shift 2 ;;
    --tag=*) tag="${1#--tag=}"; shift ;;
    *) runners+=("$1"); shift ;;
  esac
done
[[ -n "$tag" ]] || { echo "usage: $0 --tag <label> [runner...]" >&2; exit 2; }
[[ ${#runners[@]} -gt 0 ]] || runners=(kx)

cd "$(dirname "$0")/../.."
# shellcheck disable=SC1091
source scripts/cloud-common.sh >/dev/null
load_ams_env
if [[ -f ~/.kx-test-pw ]]; then AMS_TEST_PASSWORD="$(cat ~/.kx-test-pw)"; fi
export AMS_TEST_PASSWORD
out="${KX_BOTH_OUT:-/tmp/claude-0}"
mkdir -p "$out"

status=0
for target in "5282 ams_kx_fresh" "5281 ams_kx_upgrade"; do
  read -r port db <<<"$target"
  log="$out/kx-$tag-$db.log"
  AMS_API_URL="http://localhost:$port" AMS_KPROOF_CONFIRM="$db" AMS_API_LOG="/root/ams-kx-${db#ams_kx_}.log" \
    node scripts/kproof/proofs/run.mjs "${runners[@]}" --db="$db" >"$log" 2>&1
  code=$?
  echo "$db exit $code"
  grep -E "PASS|FAIL|total" "$log"
  [[ $code -eq 0 ]] || status=1
done
exit $status
