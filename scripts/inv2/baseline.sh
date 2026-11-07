#!/usr/bin/env bash
# INV2: write the baseline of <db> to <outfile> (outside the repo; never committed) and stock.csv beside it.
#   bash scripts/inv2/baseline.sh ams_modular /home/user/backups/inv2-baseline-S0.txt [schema-for-documents]
set -euo pipefail
DB="${1:?db}"; OUT="${2:?outfile}"; DOCSCHEMA="${3:-inv}"
DIR="$(cd "$(dirname "$0")" && pwd)"
PSQL=(psql -X -q -v ON_ERROR_STOP=1 -h "${PGHOST:-localhost}" -p "${PGPORT:-5544}" -U "${PGUSER:-postgres}" -d "$DB")
{ "${PSQL[@]}" -f "$DIR/baseline/metrics.sql"; "${PSQL[@]}" -v schema="$DOCSCHEMA" -f "$DIR/baseline/documents.sql"; } > "$OUT"
"${PSQL[@]}" -c "\copy (SELECT \"ProductId\",\"WarehouseId\",\"BatchId\",\"Quantity\" FROM inv.\"Stock\" ORDER BY 1,2,3) TO '${OUT%.txt}.stock.csv' CSV"
echo "baseline: $(wc -l < "$OUT") metrics -> $OUT"
