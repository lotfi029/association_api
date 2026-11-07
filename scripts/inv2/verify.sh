#!/usr/bin/env bash
# INV2: compare <db> against a baseline written by baseline.sh. The invariant metrics (stock, ledger quantities and
# sums, batches, lendable units, products' batch-tracking) MUST be identical; then verify.sql runs its structural checks.
#   bash scripts/inv2/verify.sh ams_modular /home/user/backups/inv2-baseline-S0.txt
set -euo pipefail
DB="${1:?db}"; BASE="${2:?baseline file}"
DIR="$(cd "$(dirname "$0")" && pwd)"
PSQL=(psql -X -q -v ON_ERROR_STOP=1 -h "${PGHOST:-localhost}" -p "${PGPORT:-5544}" -U "${PGUSER:-postgres}" -d "$DB")
INV='^(stock\.|ledger\.rows|ledger\.sum\.md5|ledger\.quantity\.md5|products\.batchTracked|batches\.rows|lendableUnits\.rows)'
now="$(mktemp)"; "${PSQL[@]}" -f "$DIR/baseline/metrics.sql" > "$now"
if diff <(grep -E "$INV" "$BASE") <(grep -E "$INV" "$now"); then echo "verify: invariants identical ($(grep -cE "$INV" "$now") metrics)"; else echo "verify: INVARIANTS DIFFER"; exit 1; fi
"${PSQL[@]}" -f "$DIR/verify.sql"
rm -f "$now"
