#!/bin/bash
# split-sup-ben / Phase 0 C9. Captures every GET response body this split's diff proofs compare
# against, before and after each move.
#
# Usage: capture.sh <output-dir> [moved-route-prefix]
#   <output-dir>          e.g. docs/split-baseline/phase0, docs/split-baseline/premove,
#                         docs/split-baseline/post-phase3, docs/split-baseline/post-phase4
#   [moved-route-prefix]  the prefix the SIX moved-route groups (suppliers, supplier-products,
#                         beneficiaries, needs, social-statuses, case-types) are called under.
#                         Defaults to /api/inventory (the old routes). Pass /api once Phase 3/4
#                         have given each group its own new top-level route (plan §6) - e.g.
#                         suppliers move to /api/suppliers, beneficiaries to /api/beneficiaries.
#
# Needs: BASE (default http://localhost:5080), an admin bearer token in /tmp/token.txt (from a
# prior `POST /api/auth/login`), and the fixture ids this session's Phase 0 built, sourced from
# /tmp/fixture/ids.env (WAREHOUSE_ID, PRODUCT_ID, SUPPLIER1_ID, BENEFICIARY_ID, NEED_ID,
# CASETYPE_ID - see PROGRESS.md's Phase 0 entry for how these were created).
#
# Fixed routes (report endpoints, the dashboard, the permission catalog) never change prefix -
# Inventory's own report routes do not move (plan §6's own closing line).
set -e
OUT_DIR="${1:?usage: capture.sh <output-dir> [moved-route-prefix]}"
MOVED_PREFIX="${2:-/api/inventory}"
BASE="${BASE:-http://localhost:5080}"
TOKEN="${TOKEN:-$(cat /tmp/token.txt 2>/dev/null)}"
AUTH="Authorization: Bearer $TOKEN"

if [ -f /tmp/fixture/ids.env ]; then
  # shellcheck disable=SC1091
  source /tmp/fixture/ids.env
fi

OUT="$(dirname "$0")/$OUT_DIR"
mkdir -p "$OUT"

g() { # $1 = full url path (already prefixed), $2 = output filename
  curl -s -w "\nHTTP:%{http_code}\n" "$BASE$1" -H "$AUTH" -o "$OUT/$2"
}

echo "== moved routes, prefix=$MOVED_PREFIX =="
g "$MOVED_PREFIX/suppliers" "suppliers.json"
g "$MOVED_PREFIX/suppliers?includeInactive=true" "suppliers-all.json"
[ -n "$SUPPLIER1_ID" ] && g "$MOVED_PREFIX/suppliers/$SUPPLIER1_ID/products" "supplier1-products.json"
[ -n "$PRODUCT_ID" ] && g "$MOVED_PREFIX/supplier-products/by-product/$PRODUCT_ID" "supplier-products-by-product.json"
g "$MOVED_PREFIX/beneficiaries" "beneficiaries.json"
[ -n "$BENEFICIARY_ID" ] && g "$MOVED_PREFIX/beneficiaries/$BENEFICIARY_ID" "beneficiary-detail.json"
[ -n "$BENEFICIARY_ID" ] && g "$MOVED_PREFIX/beneficiaries/$BENEFICIARY_ID/needs" "beneficiary-needs.json"
[ -n "$NEED_ID" ] && g "$MOVED_PREFIX/needs/$NEED_ID" "need-detail.json"
g "$MOVED_PREFIX/social-statuses" "social-statuses.json"
g "$MOVED_PREFIX/case-types" "case-types.json"

echo "== fixed routes (never move) =="
g "/api/inventory/reports/supplier-history?supplierType=Vendor" "report-supplier-history.json"
g "/api/inventory/reports/supplier-catalogue" "report-supplier-catalogue.json"
[ -n "$CASETYPE_ID" ] && g "/api/inventory/reports/needs-fulfilment?caseTypeId=$CASETYPE_ID" "report-needs-fulfilment.json"
[ -n "$BENEFICIARY_ID" ] && g "/api/inventory/reports/beneficiary-assistance?beneficiaryId=$BENEFICIARY_ID" "report-beneficiary-assistance.json"
[ -n "$BENEFICIARY_ID" ] && g "/api/inventory/reports/distributions?beneficiaryId=$BENEFICIARY_ID" "report-distributions.json"
g "/api/inventory/reports/aid-value" "report-aid-value.json"
g "/api/inventory/dashboard" "dashboard.json"
g "/api/permissions/catalog" "permission-catalog.json"

echo "== role-claim counts and table checksums =="
docker exec ams-modular-postgres psql -U postgres -d ams_modular -t -c "
SELECT r.\"Name\", count(*) FROM hr.\"AspNetRoleClaims\" rc JOIN hr.\"AspNetRoles\" r ON r.\"Id\" = rc.\"RoleId\"
WHERE rc.\"ClaimType\" = 'permissions' GROUP BY r.\"Name\" ORDER BY r.\"Name\";
" > "$OUT/role-claim-counts.txt"

docker exec ams-modular-postgres psql -U postgres -d ams_modular -t -c "
SELECT 'Suppliers', count(*), md5(coalesce(string_agg(\"Id\"::text, ',' ORDER BY \"Id\"),'')) FROM inv.\"Suppliers\"
UNION ALL SELECT 'SupplierProducts', count(*), md5(coalesce(string_agg(\"Id\"::text, ',' ORDER BY \"Id\"),'')) FROM inv.\"SupplierProducts\"
UNION ALL SELECT 'Beneficiaries', count(*), md5(coalesce(string_agg(\"Id\"::text, ',' ORDER BY \"Id\"),'')) FROM inv.\"Beneficiaries\"
UNION ALL SELECT 'BeneficiaryNeeds', count(*), md5(coalesce(string_agg(\"Id\"::text, ',' ORDER BY \"Id\"),'')) FROM inv.\"BeneficiaryNeeds\"
UNION ALL SELECT 'SocialStatuses', count(*), md5(coalesce(string_agg(\"Id\"::text, ',' ORDER BY \"Id\"),'')) FROM inv.\"SocialStatuses\"
UNION ALL SELECT 'CaseTypes', count(*), md5(coalesce(string_agg(\"Id\"::text, ',' ORDER BY \"Id\"),'')) FROM inv.\"CaseTypes\";
" > "$OUT/row-counts-checksums.txt"
# Once the tables have actually moved (Phase 3/4), the schema above must change from inv.* to
# sup.*/ben.* - this script's own schema-qualified queries are one of the things Phase 3/4 must
# hand-edit here, not just the moved-route prefix.

docker exec ams-modular-postgres psql -U postgres -d ams_modular -t -c "SELECT last_value FROM inv.ben_number_seq;" >> "$OUT/row-counts-checksums.txt"

echo "== wrote $OUT =="
ls "$OUT"
