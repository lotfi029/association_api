#!/usr/bin/env bash
# DEPLOY-API: generates deploy/migrate/sql/NN-<Context>.sql, the 7 idempotent EF scripts the migrate image applies.
# Run from any directory after `dotnet tool restore` and a build (CI does both). No database connection is needed.
#
# The context list and order is scripts/cloud-common.sh's MIGRATION_CONTEXTS (= ModuleDependencyOrder.SchemaOrder) -
# one list, not a copy.
#
# D7: EF wraps every migration in its own START TRANSACTION; ... COMMIT;. Inside psql --single-transaction the first
# inner COMMIT would end psql's transaction, so the rest of the script would run unprotected. Those lines (exact lines
# only, nothing else) are removed, so each context's script is ONE transaction: a failure rolls back every migration
# of that context, and nothing of a later context runs. The removed count must equal 2 x the context's migrations, or
# this script fails. A UTF-8 BOM, if any, is dropped too.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$HERE/../.." && pwd)"
OUT="$HERE/sql"
CONFIGURATION="${CONFIGURATION:-Debug}"

# shellcheck source=scripts/cloud-common.sh
source "$REPO_ROOT/scripts/cloud-common.sh"
cd "$REPO_ROOT"

rm -f "$OUT"/[0-9][0-9]-*.sql
n=0
for entry in "${MIGRATION_CONTEXTS[@]}"; do
  ctx="${entry%%|*}"; proj="${entry##*|}"
  n=$((n + 1))
  file="$OUT/$(printf '%02d' "$n")-$ctx.sql"
  raw="$(mktemp)"
  dotnet tool run dotnet-ef migrations script --idempotent --no-build --configuration "$CONFIGURATION" \
    --context "$ctx" --project "$proj" --startup-project "$proj" -o "$raw" >/dev/null

  migrations="$(grep -oE "INSERT INTO \"__EFMigrationsHistory\" \(\"MigrationId\", \"ProductVersion\"\)" "$raw" | wc -l | tr -d ' ')"
  sed -e '1s/^\xEF\xBB\xBF//' -e 's/\r$//' "$raw" > "$raw.lf"
  removed="$(grep -cxE 'START TRANSACTION;|COMMIT;' "$raw.lf" || true)"
  grep -vxE 'START TRANSACTION;|COMMIT;' "$raw.lf" > "$file"
  rm -f "$raw" "$raw.lf"

  if [ "$removed" -ne $((2 * migrations)) ]; then
    echo "[build-scripts] ERROR: $ctx removed $removed transaction lines, expected 2 x $migrations" >&2
    exit 1
  fi
  printf '[build-scripts] %s: %s migrations, removed %s transaction lines (START TRANSACTION;/COMMIT;)\n' \
    "$(basename "$file")" "$migrations" "$removed"
done
[ "$n" -eq 7 ] || { echo "[build-scripts] ERROR: expected 7 contexts, got $n" >&2; exit 1; }
