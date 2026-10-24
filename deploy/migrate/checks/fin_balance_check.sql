-- FINANCE (F2 onward): the money-ledger invariant. Returns one row per problem; 0 rows = consistent.
--   balance: an account whose cached Balance differs from the sum of its MoneyLedger rows (D-FIN-10);
--   fund:    a ledger row whose FundId differs from its account's fund (D-FIN-9 keeps them equal).
-- Read-only. Run after every money proof:
--   docker exec -i ams-modular-postgres psql -U postgres -d ams_modular -At -v ON_ERROR_STOP=1 < scripts/kproof/sql/fin_balance_check.sql
SELECT 'balance' AS problem, a."Number" AS account, a."Balance" AS cached, COALESCE(SUM(l."Amount"), 0) AS ledger
FROM fin."FinancialAccounts" a
LEFT JOIN fin."MoneyLedger" l ON l."AccountId" = a."Id"
GROUP BY a."Id", a."Number", a."Balance"
HAVING a."Balance" <> COALESCE(SUM(l."Amount"), 0)
UNION ALL
SELECT 'fund' AS problem, a."Number" AS account, l."Amount" AS cached, NULL AS ledger
FROM fin."MoneyLedger" l
JOIN fin."FinancialAccounts" a ON a."Id" = l."AccountId"
WHERE l."FundId" <> a."FundId";
