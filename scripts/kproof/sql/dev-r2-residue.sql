-- FINANCE R2-FIX-1 (I-6): the known Finance rev. 2 test residue on a DEV database - READ-ONLY, changes nothing (BR-007:
-- dev data is never deleted; it is left as is). Production starts from the migrations + the seeder only, with no kproof
-- data (docs/FINANCE-DEPLOY.md), so on production every section returns 0 rows.
--   assets:     the seven KPROOF assets numbered FA__000001…FA__000007 by the first fin13 run (before the prefix fix) - a
--               later depreciation run on dev keeps writing rows for them;
--   payroll:    the Posted no-payroll sheet for 2095-04 left by a failed fin14 attempt;
--   open:       approved entries with an open amount whose fund is a KPROOF fund (the fin14 position proof's 300 / 400 per run);
--   kproof:     a count per kind of the remaining KPROOF-named finance rows, for orientation.
-- Run: psql -h localhost -p 5544 -U postgres -d ams_modular -At -F ' | ' -v ON_ERROR_STOP=1 -f scripts/kproof/sql/dev-r2-residue.sql
SELECT 'assets' AS residue, a."Number" AS item, a."Status"::text AS state, a."Cost" AS amount
FROM fin."FixedAssets" a
WHERE a."Number" LIKE 'FA\_\_%'
UNION ALL
SELECT 'payroll', p."Number", p."Year" || '-' || lpad(p."Month"::text, 2, '0') || ' status ' || p."Status", p."Net"
FROM fin."PayrollPostings" p
WHERE p."Year" = 2095 AND p."Month" = 4 AND p."NoPayroll"
UNION ALL
SELECT 'open', e."Number", 'template ' || e."Template" || ' ' || f."NameAr", e."OpenAmount"
FROM fin."SimpleEntries" e
JOIN fin."Funds" f ON f."Id" = e."FundId"
WHERE e."Status" = 3 AND COALESCE(e."OpenAmount", 0) > 0 AND f."NameAr" LIKE 'KPROOF-%'
UNION ALL
SELECT 'kproof', 'funds', NULL, COUNT(*) FROM fin."Funds" WHERE "NameAr" LIKE 'KPROOF-%'
UNION ALL
SELECT 'kproof', 'accounts', NULL, COUNT(*) FROM fin."FinancialAccounts" WHERE "NameAr" LIKE 'KPROOF-%'
UNION ALL
SELECT 'kproof', 'borrowers', NULL, COUNT(*) FROM fin."Borrowers" WHERE "FullName" LIKE 'KPROOF-%'
ORDER BY 1, 2;
