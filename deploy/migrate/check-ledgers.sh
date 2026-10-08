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
from_grants="$(grep -oE '^REVOKE UPDATE, DELETE ON [a-z_]+\."[A-Za-z_]+" FROM ams_app;' "$HERE/99-grants.sql" \
  | sed -E 's/REVOKE UPDATE, DELETE ON (.*) FROM ams_app;/\1/' | sort -u)"

if [ -z "$from_migrations" ] || [ "$from_migrations" != "$from_grants" ]; then
  echo "[check-ledgers] MISMATCH between the migrations and deploy/migrate/99-grants.sql:" >&2
  diff <(printf '%s\n' "$from_migrations") <(printf '%s\n' "$from_grants") >&2 || true
  exit 1
fi
echo "[check-ledgers] OK: $(printf '%s\n' "$from_grants" | wc -l | tr -d ' ') insert-only ledgers, migrations = 99-grants.sql"
