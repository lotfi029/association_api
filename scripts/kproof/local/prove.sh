#!/usr/bin/env bash
# prove.sh <runner...>: kitchen API proofs (kv2) against the throwaway API; prints the failures and the totals.
. "$(dirname "${BASH_SOURCE[0]}")/common.sh"
up() { [ "$(curl -s -o /dev/null -w '%{http_code}' "$AMS_API_URL/health")" = 200 ]; }
for _ in $(seq 1 60); do up && break; sleep 1; done
up || { echo "the API does not answer on $AMS_API_URL"; exit 1; }
cd "$ROOT"
seeded="$AMS_PROOF_OUT/seeded-$AMS_PG_CONTAINER-$AMS_KPROOF_DB"
if [ ! -f "$seeded" ]; then
  node --import "$SHIM" scripts/kproof/seed-users.mjs > "$AMS_PROOF_OUT/seed.txt" 2>&1 || { tail -5 "$AMS_PROOF_OUT/seed.txt"; exit 1; }
  touch "$seeded"
fi
out="$AMS_PROOF_OUT/kv2-$(IFS=-; echo "$*").txt"
node --import "$SHIM" scripts/kproof/kv2/run.mjs "$@" > "$out" 2>&1; code=$?
grep -E 'FAIL|Error|[0-9]+/[0-9]+ pass|KV2 runners' "$out" | cut -c1-400 | tail -40
echo "exit $code, all of it in $out"; exit $code
