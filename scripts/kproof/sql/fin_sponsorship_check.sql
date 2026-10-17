-- FINANCE (F5 onward, R7): the sponsorship allocation invariant. Returns one row per problem; 0 rows = consistent.
--   installment: PaidAmount differs from the sum of the live (non-reversed) allocations pointing at it;
--   payment:     an approved sponsorship payment whose live allocations (credit rows included) add up to MORE than its
--                amount, or to anything but 0 once its reversal was approved. BS-A5: less than the amount is normal - a
--                payment pays only the periods started by its date and the rest stays plain income (no credit row).
--   orphan:      a live allocation of a payment that is not approved.
-- Read-only. Run with fin_balance_check.sql after every sponsorship proof:
--   docker exec -i ams-modular-postgres psql -U postgres -d ams_modular -At -v ON_ERROR_STOP=1 < scripts/kproof/sql/fin_sponsorship_check.sql
SELECT 'installment' AS problem, i."Id"::text AS item, i."PaidAmount" AS stored, COALESCE(SUM(a."Amount"), 0) AS allocated
FROM fin."SponsorshipInstallments" i
LEFT JOIN fin."SponsorshipAllocations" a ON a."InstallmentId" = i."Id" AND NOT a."IsReversed"
GROUP BY i."Id", i."PaidAmount"
HAVING i."PaidAmount" <> COALESCE(SUM(a."Amount"), 0)
UNION ALL
SELECT 'payment', t."Number", t."Amount", COALESCE(SUM(a."Amount"), 0)
FROM fin."FinancialTransactions" t
LEFT JOIN fin."SponsorshipAllocations" a ON a."TransactionId" = t."Id" AND NOT a."IsReversed"
WHERE t."SponsorshipId" IS NOT NULL AND t."Type" = 1 AND t."Status" = 3
GROUP BY t."Id", t."Number", t."Amount", t."ReversedByTransactionId"
HAVING (t."ReversedByTransactionId" IS NULL AND COALESCE(SUM(a."Amount"), 0) > t."Amount")
    OR (t."ReversedByTransactionId" IS NOT NULL AND COALESCE(SUM(a."Amount"), 0) <> 0)
UNION ALL
SELECT 'orphan', a."Id"::text, a."Amount", NULL
FROM fin."SponsorshipAllocations" a
JOIN fin."FinancialTransactions" t ON t."Id" = a."TransactionId"
WHERE NOT a."IsReversed" AND t."Status" <> 3;
