-- PTY (party accounts): the party-ledger invariant. Returns one row per problem; 0 rows = consistent.
--   fund:      a fund whose cash (Σ MoneyLedger) differs from Σ its sponsor + association party rows (families are
--              outside the invariant - a family account is a statement only);
--   document:  a party row that names a transaction which is not Approved (only posted money counts);
--   account:   a party row whose account does not exist;
--   pocket:    a sponsor's pocket (account, fund, sponsorship) whose balance is below zero. The association's share of a fund
--              may be: a fund may go below zero when someone confirms it (association_docs#157).
-- Read-only. Run after every money proof:
--   docker exec -i ams-modular-postgres psql -U postgres -d ams_modular -At -v ON_ERROR_STOP=1 < scripts/kproof/sql/fin_party_check.sql
WITH cash AS (
  SELECT "FundId", SUM("Amount") AS amount FROM fin."MoneyLedger" GROUP BY "FundId"
), party AS (
  SELECT e."FundId", SUM(CASE WHEN e."Direction" = 1 THEN e."Amount" ELSE -e."Amount" END) AS amount
  FROM fin."PartyLedger" e
  JOIN fin."PartyAccounts" a ON a."Id" = e."PartyAccountId"
  WHERE a."PartyType" <> 2
  GROUP BY e."FundId"
)
SELECT 'fund' AS problem, COALESCE(c."FundId", p."FundId")::text AS ref,
       COALESCE(c.amount, 0) AS cash, COALESCE(p.amount, 0) AS party
FROM cash c
FULL JOIN party p ON p."FundId" = c."FundId"
WHERE COALESCE(c.amount, 0) <> COALESCE(p.amount, 0)
UNION ALL
SELECT 'document', t."Number", NULL, e."Amount"
FROM fin."PartyLedger" e
JOIN fin."FinancialTransactions" t ON t."Id" = e."TransactionId"
WHERE t."Status" <> 3
UNION ALL
SELECT 'account', e."Id"::text, NULL, e."Amount"
FROM fin."PartyLedger" e
LEFT JOIN fin."PartyAccounts" a ON a."Id" = e."PartyAccountId"
WHERE a."Id" IS NULL
UNION ALL
SELECT 'pocket', a."Number" || ' / ' || e."FundId"::text || COALESCE(' / ' || e."SponsorshipId"::text, ''), NULL,
       SUM(CASE WHEN e."Direction" = 1 THEN e."Amount" ELSE -e."Amount" END)
FROM fin."PartyLedger" e
JOIN fin."PartyAccounts" a ON a."Id" = e."PartyAccountId"
WHERE a."PartyType" = 1
GROUP BY a."Number", e."PartyAccountId", e."FundId", e."SponsorshipId"
HAVING SUM(CASE WHEN e."Direction" = 1 THEN e."Amount" ELSE -e."Amount" END) < 0;
