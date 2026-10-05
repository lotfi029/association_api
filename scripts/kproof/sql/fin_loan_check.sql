-- FINANCE rev. 2 (L3 onward): the loan invariants. Returns one row per problem; 0 rows = consistent.
--   installment: an installment whose PaidAmount differs from the sum of its live (not reversed) allocations;
--   collected:   a loan whose CollectedAmount differs from the sum of its live allocations;
--   schedule:    a paid-out loan (Active / Paid / WrittenOff) whose installments do not add up to its NetDue;
--   payout:      "the payout is approved and not reversed" disagrees with "the loan is Active / Paid / WrittenOff";
--   collection:  an approved, not-reversed collection whose live allocations differ from its amount, or a live allocation
--                on a collection that is not approved-and-live.
-- Read-only. Run after every loan proof:
--   docker exec -i ams-modular-postgres psql -U postgres -d ams_modular -At -v ON_ERROR_STOP=1 < scripts/kproof/sql/fin_loan_check.sql
SELECT 'installment' AS problem, l."Number" || ' #' || i."SeqNo" AS item, i."PaidAmount" AS stored, COALESCE(SUM(a."Amount"), 0) AS computed
FROM fin."LoanInstallments" i
JOIN fin."Loans" l ON l."Id" = i."LoanId"
LEFT JOIN fin."LoanAllocations" a ON a."InstallmentId" = i."Id" AND NOT a."IsReversed"
GROUP BY l."Number", i."Id", i."SeqNo", i."PaidAmount"
HAVING i."PaidAmount" <> COALESCE(SUM(a."Amount"), 0)
UNION ALL
SELECT 'collected', l."Number", l."CollectedAmount", COALESCE(SUM(a."Amount"), 0)
FROM fin."Loans" l
LEFT JOIN fin."LoanAllocations" a ON a."LoanId" = l."Id" AND NOT a."IsReversed"
GROUP BY l."Id", l."Number", l."CollectedAmount"
HAVING l."CollectedAmount" <> COALESCE(SUM(a."Amount"), 0)
UNION ALL
SELECT 'schedule', l."Number", l."NetDue", COALESCE(SUM(i."Amount"), 0)
FROM fin."Loans" l
LEFT JOIN fin."LoanInstallments" i ON i."LoanId" = l."Id"
WHERE l."Status" IN (4, 5, 6)
GROUP BY l."Id", l."Number", l."NetDue"
HAVING l."NetDue" <> COALESCE(SUM(i."Amount"), 0)
UNION ALL
SELECT 'payout', l."Number", l."Status", CASE WHEN t."Id" IS NOT NULL THEN 1 ELSE 0 END
FROM fin."Loans" l
LEFT JOIN fin."FinancialTransactions" t
  ON t."Id" = l."PayoutTransactionId" AND t."Status" = 3 AND t."ReversedByTransactionId" IS NULL
WHERE (t."Id" IS NOT NULL) <> (l."Status" IN (4, 5, 6))
UNION ALL
SELECT 'collection', t."Number", t."Amount", COALESCE(SUM(a."Amount"), 0)
FROM fin."FinancialTransactions" t
LEFT JOIN fin."LoanAllocations" a ON a."TransactionId" = t."Id" AND NOT a."IsReversed"
WHERE t."LoanId" IS NOT NULL AND t."Type" = 1
GROUP BY t."Id", t."Number", t."Amount", t."Status", t."ReversedByTransactionId"
HAVING COALESCE(SUM(a."Amount"), 0) <> CASE WHEN t."Status" = 3 AND t."ReversedByTransactionId" IS NULL THEN t."Amount" ELSE 0 END;
