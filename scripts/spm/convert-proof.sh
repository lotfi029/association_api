#!/usr/bin/env bash
# SPM: proves the conversion's three guarded paths on SCRATCH copies of a pre-SPM database (DB, default ams_modular).
# Never touches DB itself; the synthetic edits are made in the copies only.
#   1 (M5) a Month×3 sponsorship whose installments were paid in full is converted to a third of its amount a month: the
#     credits are capped at each month's required and the excess stays in the balance; difference 0.
#   2 (M4) a legacy income still PendingApproval is marked IsSponsorPayment and gets no credit.
#   3 (M2) an income whose source is not its sponsor makes the conversion RAISE - nothing converted.
set -euo pipefail
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
DB="${DB:-ams_modular}"
export PGHOST="${PGHOST:-localhost}" PGPORT="${PGPORT:-5544}" PGUSER="${PGUSER:-postgres}" PGPASSWORD="${PGPASSWORD:-postgres}"
command -v dotnet >/dev/null || export PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH"
FIN=src/Modules/Finance/Finance.Infrastructure
tmp="$(mktemp -d)"
(cd "$REPO_ROOT" && dotnet ef migrations script --idempotent --no-build --context FinanceDbContext --project $FIN --startup-project $FIN -o "$tmp/all.sql") >/dev/null
sed -i '1s/^\xEF\xBB\xBF//' "$tmp/all.sql"
# split the idempotent script at the first DO block of SPMMonthlyConvert; each half becomes its own transaction
python3 - "$tmp" <<'PY'
import sys, re
d = sys.argv[1]; s = open(d + '/all.sql', encoding='utf-8').read()
s = s.replace('START TRANSACTION;', '').replace('COMMIT;', '')
i = s.index('SPMMonthlyConvert'); j = s.rindex('DO $EF$', 0, i)
open(d + '/schema.sql', 'w', encoding='utf-8').write('BEGIN;\n' + s[:j] + '\nCOMMIT;\n')
open(d + '/convert.sql', 'w', encoding='utf-8').write('BEGIN;\n' + s[j:] + '\nCOMMIT;\n')
PY
fresh() {
  psql -d postgres -qc "DROP DATABASE IF EXISTS \"$1\"" ; psql -d postgres -qc "CREATE DATABASE \"$1\" TEMPLATE template0 ENCODING 'UTF8'"
  pg_dump -d "$DB" --no-owner | psql -q -d "$1" -v ON_ERROR_STOP=1 >/dev/null
  psql -q -d "$1" -v ON_ERROR_STOP=1 -f "$tmp/schema.sql" >/dev/null 2>&1
}
pass=0; fail=0
ok() { if [ "$1" = "$2" ]; then echo "PASS $3 ($1)"; pass=$((pass+1)); else echo "FAIL $3: got $1, expected $2"; fail=$((fail+1)); fi; }

C=${DB}_spmproof
fresh "$C"
# a sponsor with exactly one Month×1 sponsorship that has live paid allocations, made Month×3 in the copy
S="$(psql -d "$C" -Atc "SELECT s.\"Id\" FROM fin.\"Sponsorships\" s WHERE s.\"IntervalUnit\" = 3 AND s.\"IntervalCount\" = 1
      AND (SELECT count(*) FROM fin.\"Sponsorships\" o WHERE o.\"SponsorSupplierId\" = s.\"SponsorSupplierId\") = 1
      AND EXISTS (SELECT 1 FROM fin.\"SponsorshipAllocations\" a WHERE a.\"SponsorshipId\" = s.\"Id\" AND a.\"InstallmentId\" IS NOT NULL AND NOT a.\"IsReversed\") LIMIT 1")"
[ -n "$S" ] || { echo "no candidate sponsorship (run the legacy runners fin5/bs first)"; exit 1; }
psql -q -d "$C" -c "UPDATE fin.\"Sponsorships\" SET \"IntervalCount\" = 3 WHERE \"Id\" = '$S'"
# M4: one more income of S, copied from an approved one, left PendingApproval
psql -q -d "$C" -v ON_ERROR_STOP=1 -c "INSERT INTO fin.\"FinancialTransactions\" SELECT (jsonb_populate_record(t, jsonb_build_object('Id', gen_random_uuid(), 'Number', 'SPMPRF-'||left(md5(random()::text),8), 'Status', 2, 'ApprovedBy', null, 'ApprovedAtUtc', null))).* FROM fin.\"FinancialTransactions\" t WHERE t.\"SponsorshipId\" = '$S' AND t.\"Type\" = 1 AND t.\"Status\" = 3 LIMIT 1" >/dev/null
psql -q -d "$C" -v ON_ERROR_STOP=1 -f "$tmp/convert.sql" >/dev/null 2>"$tmp/err1.txt" && conv=yes || conv=no
ok "$conv" yes "conversion succeeds on the synthetic copy (self-check difference 0)"
moved="$(psql -d "$C" -Atc "WITH o AS (SELECT sum(a.\"Amount\") v FROM fin.\"SponsorshipAllocations\" a JOIN fin.\"FinancialTransactions\" t ON t.\"Id\" = a.\"TransactionId\" WHERE a.\"SponsorshipId\" = '$S' AND a.\"InstallmentId\" IS NOT NULL AND NOT a.\"IsReversed\" AND t.\"Status\" = 3),
  n AS (SELECT sum(k.\"Amount\") v FROM fin.\"SponsorMonthCredits\" k JOIN fin.\"FinancialTransactions\" t ON t.\"Id\" = k.\"TransactionId\" WHERE t.\"SponsorshipId\" = '$S')
  SELECT (o.v > n.v)::text FROM o, n")"
ok "$moved" true "M5: credits capped at each month's required, the excess left in the balance"
over="$(psql -d "$C" -Atc "SELECT count(*) FROM (SELECT k.\"Month\", sum(k.\"Amount\") v FROM fin.\"SponsorMonthCredits\" k JOIN fin.\"FinancialTransactions\" t ON t.\"Id\" = k.\"TransactionId\" WHERE t.\"SponsorshipId\" = '$S' GROUP BY 1) x, fin.\"Sponsorships\" s WHERE s.\"Id\" = '$S' AND x.v > s.\"MonthlyAmount\"")"
ok "$over" 0 "M5: no sponsor-month credited above its required"
pend="$(psql -d "$C" -Atc "SELECT count(*) FILTER (WHERE t.\"IsSponsorPayment\")||'/'||count(*) FILTER (WHERE EXISTS (SELECT 1 FROM fin.\"SponsorMonthCredits\" k WHERE k.\"TransactionId\" = t.\"Id\")) FROM fin.\"FinancialTransactions\" t WHERE t.\"SponsorshipId\" = '$S' AND t.\"Status\" = 2")"
ok "$pend" "1/0" "M4: the pending legacy income is marked a sponsor payment and has no credit"

C2=${DB}_spmproof2
fresh "$C2"
psql -q -d "$C2" -c "UPDATE fin.\"FinancialTransactions\" SET \"SourceSupplierId\" = gen_random_uuid() WHERE \"Id\" = (SELECT \"Id\" FROM fin.\"FinancialTransactions\" WHERE \"SponsorshipId\" IS NOT NULL AND \"Type\" = 1 LIMIT 1)"
psql -q -d "$C2" -v ON_ERROR_STOP=1 -f "$tmp/convert.sql" >/dev/null 2>"$tmp/err2.txt" && conv2=yes || conv2=no
ok "$conv2" no "M2: a mismatching source makes the conversion RAISE"
grep -q "nothing converted" "$tmp/err2.txt" && ok yes yes "M2: the message says nothing converted (counts only)" || ok no yes "M2 message"
n2="$(psql -d "$C2" -Atc "SELECT count(*) FROM fin.\"Sponsorships\" WHERE \"Model\" = 2")"
ok "$n2" 0 "M2: nothing converted after the refusal"
psql -d postgres -qc "DROP DATABASE IF EXISTS \"$C\"" ; psql -d postgres -qc "DROP DATABASE IF EXISTS \"$C2\""
echo "convert-proof: $pass passed, $fail failed"; [ "$fail" -eq 0 ]
