#!/usr/bin/env bash
# DEPLOY-API: post-deploy checks, read-only, run in the db container.
#   ./checks.sh [database]     (default: POSTGRES_DB from .env)
#   - catalog: the Admin role holds every permission (= GET /api/permissions/catalog)
#   - fin: the table and sequence counts
#   - the three money checks (fin_balance / fin_sponsorship / fin_loan): 0 rows each
#   - for information: the last backup, and how many web pushes were sent and refused in the last day
# DEPLOY-FIX-1: the expected counts and the check SQL come from the migrate image of IMAGE_TAG (the sha being deployed:
# deploy.sh / rollback.sh export it, otherwise .env's) - /migrate/expect.env and /migrate/checks/*.sql - so a release
# that changes a count needs no copy into /opt/ams. Precedence per count: an EXPECT_* variable in the environment, then
# the image's expect.env, then the defaults below (for a migrate image built before DEPLOY-FIX-1). The SQL falls back
# to the copies in this folder the same way.
# Exits 1 on any mismatch.
set -euo pipefail
# shellcheck source=deploy/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
require_env_file

DB="${1:-$(pg_db)}"
[[ "$DB" =~ ^[A-Za-z0-9_]+$ ]] || die "bad database name '$DB'"
TAG="${IMAGE_TAG:-$(env_value IMAGE_TAG)}"

# image_file <path>: prints a file of the migrate image, or fails (no such file, or no image).
image_file() { dc run --rm --no-deps -T --entrypoint cat migrate "$1" 2>/dev/null; }

declare -A DEFAULTS=([EXPECT_CATALOG]=203 [EXPECT_FIN_TABLES]=31 [EXPECT_FIN_SEQUENCES]=12)
declare -A FROM_IMAGE=()
if image_env="$(image_file /migrate/expect.env)"; then
  while IFS= read -r line; do
    line="${line%$'\r'}"
    [[ "$line" =~ ^(EXPECT_[A-Z_]+)=([0-9]+)$ ]] && FROM_IMAGE["${BASH_REMATCH[1]}"]="${BASH_REMATCH[2]}"
  done <<< "$image_env"
  log "expected counts from ams-migrate:$TAG /migrate/expect.env"
else
  log "ams-migrate:$TAG has no /migrate/expect.env (built before DEPLOY-FIX-1) - using this script's defaults"
fi

expect() { # expect <NAME>: environment, then image, then default; logs the source
  local name="$1" value source
  if [ -n "${!name:-}" ]; then value="${!name}"; source="environment"
  elif [ -n "${FROM_IMAGE[$name]:-}" ]; then value="${FROM_IMAGE[$name]}"; source="image"
  else value="${DEFAULTS[$name]}"; source="default"; fi
  [[ "$value" =~ ^[0-9]+$ ]] || die "$name='$value' is not a number"
  log "     $name=$value ($source)" >&2
  printf '%s' "$value"
}
EXPECT_CATALOG="$(expect EXPECT_CATALOG)"
EXPECT_FIN_TABLES="$(expect EXPECT_FIN_TABLES)"
EXPECT_FIN_SEQUENCES="$(expect EXPECT_FIN_SEQUENCES)"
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
  if ! sql="$(image_file "/migrate/checks/$f.sql")" || [ -z "$sql" ]; then
    sql=""
    for local_copy in "$DEPLOY_DIR/checks/$f.sql" "$DEPLOY_DIR/migrate/checks/$f.sql"; do
      if [ -s "$local_copy" ]; then sql="$(cat "$local_copy")"; log "     $f from $local_copy (not in the image)"; break; fi
    done
    [ -n "$sql" ] || die "$f.sql is neither in ams-migrate:$TAG nor in $DEPLOY_DIR"
  fi
  rows="$(db_psql "$DB" -At <<< "$sql")"
  if [ -z "$rows" ]; then log "OK   $f: 0 rows"; else log "FAIL $f: $(printf '%s\n' "$rows" | wc -l) row(s)"; printf '%s\n' "$rows"; failed=1; fi
done

last="$(cat "$(env_value BACKUP_DIR)/.last-success" 2>/dev/null || true)"
log "last successful backup: ${last:-none yet}"

# For information only: whatever happens here, the deploy goes on. An image from before association_docs#311 has no such file.
push="$({ image_file /migrate/checks/ntf_push_day.sql || cat "$DEPLOY_DIR/migrate/checks/ntf_push_day.sql"; } 2>/dev/null | db_psql "$DB" -At 2>/dev/null || true)"
log "${push:-web push in the last day: not known}"

[ "$failed" -eq 0 ] || die "checks failed on $DB"
log "all checks passed on $DB"
