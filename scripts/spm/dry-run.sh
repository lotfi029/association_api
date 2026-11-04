#!/usr/bin/env bash
# SPM (plan §7, owner revision M2): the conversion dry run on a COPY of a database. Never touches DB itself.
#   DB=ams_modular ./scripts/spm/dry-run.sh            (dev; default)
#   DB=ams_modular_prodcopy ./scripts/spm/dry-run.sh   (a restored production copy - run this before deploying)
# Copies DB to ${DB}_spmdry (pg_dump | psql, so DB may stay in use), applies the pending Finance + Beneficiaries
# migrations (the self-checking SPMMonthlyConvert included), prints the counts-only report and also saves the
# legacy checksums taken BEFORE the migrations. Output: $OUT (default ./spm-dry-run.md). Exit 1 = the conversion refused.
set -euo pipefail
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
DB="${DB:-ams_modular}"
COPY="${DB}_spmdry"
OUT="${OUT:-$PWD/spm-dry-run.md}"
PGHOST="${PGHOST:-localhost}"; PGPORT="${PGPORT:-5544}"; PGUSER="${PGUSER:-postgres}"; export PGHOST PGPORT PGUSER
export PGPASSWORD="${PGPASSWORD:-postgres}"
command -v dotnet >/dev/null || export PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH"

psql -d postgres -qc "DROP DATABASE IF EXISTS \"$COPY\""
psql -d postgres -qc "CREATE DATABASE \"$COPY\" TEMPLATE template0 ENCODING 'UTF8'"
pg_dump -d "$DB" --no-owner | psql -q -d "$COPY" -v ON_ERROR_STOP=1 >/dev/null

checksums() {
  psql -d "$COPY" -Atc "SELECT 'SponsorshipInstallments '||count(*)||' '||coalesce(md5(string_agg(i::text,'' ORDER BY i.\"Id\")),'-') FROM fin.\"SponsorshipInstallments\" i
                       UNION ALL SELECT 'SponsorshipAllocations '||count(*)||' '||coalesce(md5(string_agg(a::text,'' ORDER BY a.\"Id\")),'-') FROM fin.\"SponsorshipAllocations\" a
                       UNION ALL SELECT 'FinancialTransactions (legacy columns) '||count(*)||' '||coalesce(md5(string_agg(row(t.\"Id\",t.\"Amount\",t.\"Status\",t.\"SponsorshipId\",t.\"SourceSupplierId\",t.\"Date\")::text,'' ORDER BY t.\"Id\")),'-') FROM fin.\"FinancialTransactions\" t"
}
before="$(checksums)"

tmp="$(mktemp -d)"
for ctx in BeneficiariesDbContext:src/Modules/Beneficiaries/Beneficiaries.Infrastructure FinanceDbContext:src/Modules/Finance/Finance.Infrastructure; do
  (cd "$REPO_ROOT" && dotnet ef migrations script --idempotent --no-build --context "${ctx%%:*}" \
     --project "${ctx#*:}" --startup-project "${ctx#*:}" -o "$tmp/${ctx%%:*}.sql") >/dev/null
  sed -i '1s/^\xEF\xBB\xBF//' "$tmp/${ctx%%:*}.sql"
  if ! psql -q -d "$COPY" -v ON_ERROR_STOP=1 -f "$tmp/${ctx%%:*}.sql" 2>"$tmp/err.txt"; then
    echo "DRY RUN FAILED on ${ctx%%:*}:"; grep -E "ERROR|EXCEPTION" "$tmp/err.txt" | head -5; exit 1
  fi
done
after="$(checksums)"

{
  echo "# Sponsorships by month - conversion dry run"
  echo
  echo "Source database: \`$DB\` (copied to \`$COPY\`), $(date -u +%Y-%m-%dT%H:%MZ). Counts and numbers only - no names."
  echo
  psql -d "$COPY" -q -f "$REPO_ROOT/scripts/spm/report.sql"
  echo
  echo "## Legacy checksums before / after the migrations"
  echo '```'; echo "before:"; echo "$before"; echo "after:"; echo "$after"; echo '```'
  [ "$before" = "$after" ] && echo "Legacy rows unchanged: YES" || echo "Legacy rows unchanged: NO"
} > "$OUT"
echo "dry run OK -> $OUT"
