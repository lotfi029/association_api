#!/usr/bin/env bash
# Linux cloud container only. Not for local Windows.
#
# CLOUD-0A exit checks, and the first thing every cloud API session runs. Exits non-zero on the
# first failure; if it fails, fix the environment before writing any feature code.
#   1. setup -> seed-users -> kproof-data, TWICE (the second pass must succeed as a no-op)
#   2. every kproof.<role>@local logs in (200); GET /api/permissions/catalog = EXPECTED_CATALOG below (167)
#   3. role-claim counts; \dt kit.* = 30 tables, inv.* = 31, fin.* = 34 (the EXPECTED_* constants below)
#   4. scripts/cloud-fresh-check.sh (scratch database bring-up, then dropped)
#   5. the nameEn and domain-throws gates, then scripts/format-check.sh (the format gate on a CRLF copy of the tree, untracked
#      files included)
set -euo pipefail

# shellcheck source=scripts/cloud-common.sh
source "$(dirname "${BASH_SOURCE[0]}")/cloud-common.sh"
cd "$REPO_ROOT"
require_secret_vars

EXPECTED_CATALOG=167  # association_docs#296: +1 Notifications.Settings.Manage (Admin only). association_docs#224, #225: -5 (Finance.Entries.*, Finance.PartyAccounts.Move, Beneficiaries.SponsorOrders.ChargeAssociation). association_docs#213: +1 Finance.Funds.AllowNegative (Admin only). RR: +3 module settings permissions. Needs journey: +1 Beneficiaries.Needs.ViewMoney (FinanceManager, Accountant). NWF: +1 Inventory.Beneficiaries.Needs.Delete (Admin only). RAP: -6 (Finance.Assets.*, Finance.Payroll.*). PTY: +2 PartyAccounts.Move, SponsorOrders.ChargeAssociation. PO-6S: +1 Kitchen.Purchases.Manage. NOAPP: -10 Approve permissions (approval steps removed). KLF: -3 destination permissions. KL-A6: -3 warehouse keeper permissions. KL: -1 Kitchen.Extras.Approve. PNK: -9 kitchens/seasons/requests. KST: -3 kitchen staff permissions. KPC: -4 kitchen permissions that gated nothing. KPW: -6 (Kitchen.Plans.*, Kitchen.Purchases.Approve). KD-3: +3 kitchen purchase order approvals/receive. SPN-REMOVE: -8 old Finance sponsorship/program permissions. SPN: +9 sponsorship engine. SE-1: +5 Finance.Programs.*. FIX-I3: +1 Identity.Audit.View (Admin only). HR-REDESIGN: -16 (8 HR.Leaves.*, 4 employee files, Identity.PasswordPolicy.*/AccessPolicy.*). KV2-K9: +15 Kitchen deletes. KV2-K8: +1 Kitchen.MealDistributions.OverrideBatch. KV2-K4: +2 Kitchen.Destinations.View/Manage. INV3 P6: -2 Batches.* (obsolete). INV3 P3: +6 OpeningBalances.* (4), Adjustments.Approve, Receipts.OverReceive. INV3 P2: +3 Inventory.ItemAttributes.*. INV2-S6: -29 old document permissions. INV2-S2 (217): +9 Inventory.StockEntries.* / StockCounts.* (S6 removes the old document permissions). LR L1: +4 Lending.View/Manage, Retirement.Request/Approve. FC A4 (release 2): +1 Inventory.Beneficiaries.Export (FC A1 release 1: 203). BS-A1: −6 (Needs); BS-A3: +2 Attachments.View/.Manage; BS-A4: +1 Inventory.Beneficiaries.Delete; FAM-A2: +2 Members.Health, Restructure
declare -A EXPECTED_CLAIMS=(
  [Admin]=167 [Storekeeper]=22 [InventoryManager]=55 [KitchenManager]=48
  [Cook]=23 [HR]=16 [Manager]=1 [Employee]=0
  [FinanceManager]=32 [Accountant]=22 [LoansOfficer]=3
  [Auditor]=52 [BeneficiaryOfficer]=9 [BeneficiariesManager]=11 [SponsorshipOfficer]=10  # RR: the 15 roles of RoleCatalog.cs. Needs journey: +1 Beneficiaries.Needs.ViewMoney (FinanceManager, Accountant). RAP: FinanceManager -6, Accountant -3
)
EXPECTED_KIT_TABLES=30  # Request keys: +1 HandledRequests. PNK: kitchens/seasons/requests removed. KV2-K2: the rebuilt kitchen (plan §C.2)
EXPECTED_INV_TABLES=31  # NWF N2: +1 PurchaseOrderNeeds. D12: +1 WarehouseCategories. INV3 P3: the ERD set (engine, 5 documents in StockDocuments, Attachments merged). INV3 P2: -3 (Products, ProductCategories, ProductStockLevels) Items, ItemGroups, ItemReorderLevels replace them, +6 new masters; P3 replaces the engine, P7 = 29. INV2: +5 (S1: StockEntries, StockEntryItems, StockCounts, StockCountItems, Attachments), -15 to inv_legacy (S5). LR L1: 38
EXPECTED_FIN_TABLES=34  # association_docs#140: +2 LoanWriteOffs, LoanWriteOffReversals. NWF N3: +1 TransactionNeeds.

for pass in 1 2; do
  log "=== pass $pass: cloud-setup.sh"
  bash scripts/cloud-setup.sh
  log "=== pass $pass: cloud-seed-users.sh"
  bash scripts/cloud-seed-users.sh
  log "=== pass $pass: cloud-kproof-data.sh"
  bash scripts/cloud-kproof-data.sh
done

log "=== logins + catalog"
load_ams_env
node scripts/kproof/check-logins.mjs "$EXPECTED_CATALOG"

log "=== role-claim counts"
claims="$(psql_db "$PG_DB" -tA -F '|' -c "
  SELECT r.\"Name\", count(c.\"Id\")
  FROM hr.\"AspNetRoles\" r LEFT JOIN hr.\"AspNetRoleClaims\" c ON c.\"RoleId\" = r.\"Id\"
  GROUP BY r.\"Name\" ORDER BY r.\"Name\"")"
echo "$claims"
for role in "${!EXPECTED_CLAIMS[@]}"; do
  got="$(awk -F'|' -v r="$role" '$1 == r { print $2 }' <<<"$claims")"
  [ "$got" = "${EXPECTED_CLAIMS[$role]}" ] || die "role $role has '${got:-missing}' claims, expected ${EXPECTED_CLAIMS[$role]}"
done
log "role-claim counts OK"

log "=== kit tables"
kit="$(psql_db "$PG_DB" -tAc "SELECT count(*) FROM pg_tables WHERE schemaname = 'kit'")"
psql_db "$PG_DB" -c '\dt kit.*'
[ "$kit" = "$EXPECTED_KIT_TABLES" ] || die "kit has $kit tables, expected $EXPECTED_KIT_TABLES"
log "kit tables = $kit OK"

log "=== inv tables"
inv="$(psql_db "$PG_DB" -tAc "SELECT count(*) FROM pg_tables WHERE schemaname = 'inv'")"
[ "$inv" = "$EXPECTED_INV_TABLES" ] || die "inv has $inv tables, expected $EXPECTED_INV_TABLES"
log "inv tables = $inv OK"

log "=== fin tables"
fin="$(psql_db "$PG_DB" -tAc "SELECT count(*) FROM pg_tables WHERE schemaname = 'fin'")"
[ "$fin" = "$EXPECTED_FIN_TABLES" ] || die "fin has $fin tables, expected $EXPECTED_FIN_TABLES"
log "fin tables = $fin OK"

log "=== fresh-database bring-up"
bash scripts/cloud-fresh-check.sh

log "=== format (R2-FIX-2 E-4: dotnet format --verify-no-changes on a CRLF copy)"
bash scripts/check-nameen.sh || die "an English-name member is back (Arabic-only data)"
bash scripts/check-domain-throws.sh || die "a domain project throws"
bash scripts/format-check.sh || die "format check failed - run 'dotnet format Ams.Modular.slnx' on a CRLF checkout"

log "postgres server_version: $(psql_db "$PG_DB" -tAc 'SHOW server_version') ($(cat "$HOME/.ams-pg-mode" 2>/dev/null || echo unknown))"
log "ALL CLOUD-0A CHECKS PASSED"
