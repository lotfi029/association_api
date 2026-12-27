-- FINANCE (F2 onward): the money-ledger invariant. Returns one row per problem; 0 rows = consistent.
--   balance: an account whose cached Balance differs from the sum of its MoneyLedger rows (D-FIN-10);
--   fund-transfer: a transfer between funds (or its reversal) that is not two rows on one account adding up to zero;
--   pocket: a sponsorship program's pocket below zero.
-- Read-only. Run after every money proof:
--   docker exec -i ams-modular-postgres psql -U postgres -d ams_modular -At -v ON_ERROR_STOP=1 < scripts/kproof/sql/fin_balance_check.sql
SELECT 'balance' AS problem, a."Number" AS account, a."Balance" AS cached, COALESCE(SUM(l."Amount"), 0) AS ledger
FROM fin."FinancialAccounts" a
LEFT JOIN fin."MoneyLedger" l ON l."AccountId" = a."Id"
GROUP BY a."Id", a."Number", a."Balance"
HAVING a."Balance" <> COALESCE(SUM(l."Amount"), 0)
UNION ALL
SELECT 'fund-transfer', t."Number", t."Amount", SUM(l."Amount")
FROM fin."MoneyLedger" l
JOIN fin."FinancialTransactions" t ON t."Id" = l."TransactionId"
WHERE l."EntryType" IN (10, 11)
GROUP BY t."Id", t."Number", t."Amount"
HAVING SUM(l."Amount") <> 0 OR count(*) <> 2 OR count(DISTINCT l."AccountId") <> 1
UNION ALL
SELECT 'pocket', f."Code", SUM(l."Amount"), 0
FROM fin."MoneyLedger" l
JOIN fin."Funds" f ON f."Id" = l."FundId"
WHERE f."ParentFundId" IS NOT NULL
GROUP BY f."Id", f."Code"
HAVING SUM(l."Amount") < 0;
