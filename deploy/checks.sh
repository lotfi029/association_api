#!/usr/bin/env bash
# DEPLOY-API: post-deploy checks, read-only, run in the db container.
#   ./checks.sh [database]     (default: POSTGRES_DB from .env)
#   - catalog: the Admin role holds every permission (203 claims = GET /api/permissions/catalog; KX +4, BS -3, FAM +2)
#   - fin: 31 tables (FAM-A4: + SponsorshipEvents), 12 sequences
#   - the three money checks (fin_balance / fin_sponsorship / fin_loan): 0 rows each
# Exits 1 on any mismatch.
set -euo pipefail
# shellcheck source=deploy/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
require_env_file

DB="${1:-$(pg_db)}"
[[ "$DB" =~ ^[A-Za-z0-9_]+$ ]] || die "bad database name '$DB'"
EXPECT_CATALOG="${EXPECT_CATALOG:-203}" EXPECT_FIN_TABLES="${EXPECT_FIN_TABLES:-31}" EXPECT_FIN_SEQUENCES="${EXPECT_FIN_SEQUENCES:-12}"
failed=0

check() { # check <name> <expected> <actual>
  if [ "$2" = "$3" ]; then log "OK   $1 = $3"; else log "FAIL $1 = $3 (expected $2)"; failed=1; fi
}

q() { db_psql "$DB" -At -c "$1"; }

check "catalog (Admin role claims)" "$EXPECT_CATALOG" \
  "$(q "SELECT count(*) FROM hr.\"AspNetRoleClaims\" c JOIN hr.\"AspNetRoles\" r ON r.\"Id\" = c.\"RoleId\" WHERE r.\"Name\" = 'Admin'")"
check "fin tables" "$EXPECT_FIN_TABLES" "$(q "SELECT count(*) FROM pg_tables WHERE schemaname = 'fin'")"
check "fin sequences" "$EXPECT_FIN_SEQUENCES" "$(q "SELECT count(*) FROM pg_sequences WHERE schemaname = 'fin'")"

for f in fin_balance_check fin_sponsorship_check fin_loan_check; do
  rows="$(db_psql "$DB" -At < "$DEPLOY_DIR/checks/$f.sql")"
  if [ -z "$rows" ]; then log "OK   $f: 0 rows"; else log "FAIL $f: $(printf '%s\n' "$rows" | wc -l) row(s)"; printf '%s\n' "$rows"; failed=1; fi
done

last="$(cat "$(env_value BACKUP_DIR)/.last-success" 2>/dev/null || true)"
log "last successful backup: ${last:-none yet}"

[ "$failed" -eq 0 ] || die "checks failed on $DB"
log "all checks passed on $DB"
