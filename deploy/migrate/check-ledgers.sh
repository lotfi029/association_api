#!/usr/bin/env bash
# DEPLOY-API (D1): fails when 99-grants.sql's insert-only list and the migrations disagree. The source of truth is the
# migrations' own `REVOKE UPDATE, DELETE ON <schema>."<Table>" FROM PUBLIC` lines; 99-grants.sql must revoke UPDATE,
# DELETE from ams_app on exactly those tables, no more, no fewer.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$HERE/../.." && pwd)"

mapfile -t dirs < <(find "$REPO_ROOT/src" -type d -name Migrations)
from_migrations="$(grep -rhoE 'REVOKE UPDATE, DELETE ON [a-z_]+\.\\?"[A-Za-z_]+\\?" FROM PUBLIC' "${dirs[@]}" \
  | sed -E 's/\\//g; s/REVOKE UPDATE, DELETE ON (.*) FROM PUBLIC/\1/' | sort -u)"
# INV3-P3: a ledger a later migration drops is named in that migration as `// check-ledgers: dropped <schema>."<Table>"`
# and leaves the list (its REVOKE stays in the older migration's history).
dropped="$(grep -rhoE 'check-ledgers: dropped [a-z_]+\."[A-Za-z_]+"' "${dirs[@]}" | sed -E 's/check-ledgers: dropped //' | sort -u)"
if [ -n "$dropped" ]; then
  from_migrations="$(comm -23 <(printf '%s\n' "$from_migrations") <(printf '%s\n' "$dropped"))"
fi
from_grants="$(grep -oE '^REVOKE UPDATE, DELETE ON [a-z_]+\."[A-Za-z_]+" FROM ams_app;' "$HERE/99-grants.sql" \
  | sed -E 's/REVOKE UPDATE, DELETE ON (.*) FROM ams_app;/\1/' | sort -u)"

if [ -z "$from_migrations" ] || [ "$from_migrations" != "$from_grants" ]; then
  echo "[check-ledgers] MISMATCH between the migrations and deploy/migrate/99-grants.sql:" >&2
  diff <(printf '%s\n' "$from_migrations") <(printf '%s\n' "$from_grants") >&2 || true
  exit 1
fi

# FAM-A5 (F4): the "UPDATE only" list - tables a migration revokes UPDATE (not DELETE) on, because one guarded path may
# still delete (ben."FamilyEvents": the family delete). Same rule: 99-grants.sql revokes UPDATE from ams_app on exactly those.
update_migrations="$(grep -rhoE 'REVOKE UPDATE ON [a-z_]+\.\\?"[A-Za-z_]+\\?" FROM PUBLIC' "${dirs[@]}" \
  | sed -E 's/\\//g; s/REVOKE UPDATE ON (.*) FROM PUBLIC/\1/' | sort -u)"
update_grants="$(grep -oE '^REVOKE UPDATE ON [a-z_]+\."[A-Za-z_]+" FROM ams_app;' "$HERE/99-grants.sql" \
  | sed -E 's/REVOKE UPDATE ON (.*) FROM ams_app;/\1/' | sort -u)"
if [ "$update_migrations" != "$update_grants" ]; then
  echo "[check-ledgers] MISMATCH in the UPDATE-only list between the migrations and deploy/migrate/99-grants.sql:" >&2
  diff <(printf '%s\n' "$update_migrations") <(printf '%s\n' "$update_grants") >&2 || true
  exit 1
fi
delete_migrations="$(grep -rhoE 'REVOKE DELETE ON [a-z_]+\.\\?"[A-Za-z_]+\\?" FROM PUBLIC' "${dirs[@]}" \
  | sed -E 's/\\//g; s/REVOKE DELETE ON (.*) FROM PUBLIC/\1/' | sort -u)"
if [ -n "$dropped" ]; then
  delete_migrations="$(comm -23 <(printf '%s\n' "$delete_migrations") <(printf '%s\n' "$dropped") | sed '/^$/d')"
fi
delete_grants="$( (grep -oE '^REVOKE DELETE ON [a-z_]+\."[A-Za-z_]+" FROM ams_app;' "$HERE/99-grants.sql" || true) \
  | sed -E 's/REVOKE DELETE ON (.*) FROM ams_app;/\1/' | sort -u)"
if [ "$delete_migrations" != "$delete_grants" ]; then
  echo "[check-ledgers] MISMATCH in the DELETE-only list between the migrations and deploy/migrate/99-grants.sql:" >&2
  diff <(printf '%s\n' "$delete_migrations") <(printf '%s\n' "$delete_grants") >&2 || true
  exit 1
fi
echo "[check-ledgers] OK: $(printf '%s\n' "$from_grants" | wc -l | tr -d ' ') insert-only ledgers + $(printf '%s\n' "$update_grants" | grep -c . || true) UPDATE-only, migrations = 99-grants.sql"
