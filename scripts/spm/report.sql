-- SPM (plan §7.5): the conversion report - COUNTS AND NUMBERS ONLY (no names, no ids). Run on a database where
-- SPMMonthlyConvert has been applied (scripts/spm/dry-run.sh). Prints Markdown.
\pset format unaligned
\pset tuples_only on
\pset footer off
SELECT '## Sponsorships';
SELECT '| model | status | count |' UNION ALL SELECT '|---|---|---|';
SELECT format('| %s | %s | %s |', "Model", "Status", count(*)) FROM fin."Sponsorships" GROUP BY "Model", "Status" ORDER BY 1;
SELECT '';
SELECT '## Flagged (stay Model 1): Day/Week periods or a monthly amount that rounds to 0';
SELECT format('- %s rows: unit %s × %s', count(*), "IntervalUnit", "IntervalCount") FROM fin."Sponsorships" WHERE "Model" = 1 GROUP BY "IntervalUnit", "IntervalCount";
SELECT format('- total flagged: %s', count(*)) FROM fin."Sponsorships" WHERE "Model" = 1;
SELECT '';
SELECT '## Rounding (Month×N / Year×N where amount ÷ periods is not exact to 2 decimals)';
SELECT format('- %s rows; largest per-month rounding %s', count(*), coalesce(max(abs("Amount" - "MonthlyAmount" * CASE "IntervalUnit" WHEN 3 THEN "IntervalCount" ELSE 12 * "IntervalCount" END)), 0))
FROM fin."Sponsorships" WHERE "Model" = 2 AND "Amount" <> "MonthlyAmount" * CASE "IntervalUnit" WHEN 3 THEN "IntervalCount" ELSE 12 * "IntervalCount" END;
SELECT '';
SELECT '## Per sponsor: old collected = Σ credits + balance (difference must be 0)';
SELECT '| sponsor # | old collected | Σ credits | balance | difference |' UNION ALL SELECT '|---|---|---|---|---|';
WITH paid AS (
    SELECT t."SourceSupplierId" AS sup, t."Id", t."Amount" FROM fin."FinancialTransactions" t
    WHERE t."IsSponsorPayment" AND t."Type" = 1 AND t."Status" = 3
      AND NOT EXISTS (SELECT 1 FROM fin."FinancialTransactions" r WHERE r."ReversesTransactionId" = t."Id" AND r."Status" = 3)),
old AS (SELECT s."SponsorSupplierId" AS sup, sum(t."Amount") v FROM fin."FinancialTransactions" t JOIN fin."Sponsorships" s ON s."Id" = t."SponsorshipId"
        WHERE s."Model" = 2 AND t."Type" = 1 AND t."Status" = 3
          AND NOT EXISTS (SELECT 1 FROM fin."FinancialTransactions" r WHERE r."ReversesTransactionId" = t."Id" AND r."Status" = 3)
        GROUP BY 1),
cr AS (SELECT k."SupplierId" AS sup, sum(k."Amount") v FROM fin."SponsorMonthCredits" k JOIN paid p ON p."Id" = k."TransactionId" WHERE NOT k."IsCancelled" GROUP BY 1),
pay AS (SELECT sup, sum("Amount") v FROM paid GROUP BY 1),
sp AS (SELECT DISTINCT "SponsorSupplierId" AS sup FROM fin."Sponsorships" WHERE "Model" = 2)
SELECT format('| %s | %s | %s | %s | %s |', row_number() OVER (ORDER BY sp.sup), coalesce(o.v, 0), coalesce(c.v, 0),
              coalesce(p.v, 0) - coalesce(c.v, 0), coalesce(o.v, 0) - (coalesce(c.v, 0) + coalesce(p.v, 0) - coalesce(c.v, 0)))
FROM sp LEFT JOIN old o ON o.sup = sp.sup LEFT JOIN cr c ON c.sup = sp.sup LEFT JOIN pay p ON p.sup = sp.sup;
SELECT '';
SELECT '## Per month: old collected for the month (live allocations, converted rows) vs new المدفوع (credits)';
SELECT '| month | old allocated | new credits | capped into balance |' UNION ALL SELECT '|---|---|---|---|';
WITH old AS (SELECT date_trunc('month', i."DueDate")::date m, sum(a."Amount") v
             FROM fin."SponsorshipAllocations" a JOIN fin."SponsorshipInstallments" i ON i."Id" = a."InstallmentId"
             JOIN fin."Sponsorships" s ON s."Id" = a."SponsorshipId" JOIN fin."FinancialTransactions" t ON t."Id" = a."TransactionId"
             WHERE s."Model" = 2 AND NOT a."IsReversed" AND t."Status" = 3
               AND NOT EXISTS (SELECT 1 FROM fin."FinancialTransactions" r WHERE r."ReversesTransactionId" = t."Id" AND r."Status" = 3)
             GROUP BY 1),
new AS (SELECT "Month" m, sum("Amount") v FROM fin."SponsorMonthCredits" WHERE NOT "IsCancelled" GROUP BY 1)
SELECT format('| %s | %s | %s | %s |', to_char(coalesce(o.m, n.m), 'MM/YYYY'), coalesce(o.v, 0), coalesce(n.v, 0), coalesce(o.v, 0) - coalesce(n.v, 0))
FROM old o FULL JOIN new n ON n.m = o.m ORDER BY coalesce(o.m, n.m);
SELECT '';
SELECT '## Capped sponsor-months (M5: old allocations above the month''s required; excess stays in the balance)';
WITH old AS (SELECT s."SponsorSupplierId" sup, date_trunc('month', i."DueDate")::date m, sum(a."Amount") v
             FROM fin."SponsorshipAllocations" a JOIN fin."SponsorshipInstallments" i ON i."Id" = a."InstallmentId"
             JOIN fin."Sponsorships" s ON s."Id" = a."SponsorshipId" JOIN fin."FinancialTransactions" t ON t."Id" = a."TransactionId"
             WHERE s."Model" = 2 AND NOT a."IsReversed" AND t."Status" = 3
               AND NOT EXISTS (SELECT 1 FROM fin."FinancialTransactions" r WHERE r."ReversesTransactionId" = t."Id" AND r."Status" = 3)
             GROUP BY 1, 2),
new AS (SELECT "SupplierId" sup, "Month" m, sum("Amount") v FROM fin."SponsorMonthCredits" WHERE NOT "IsCancelled" GROUP BY 1, 2)
SELECT format('- %s sponsor-months capped, %s moved to balances', count(*), coalesce(sum(o.v - coalesce(n.v, 0)), 0))
FROM old o LEFT JOIN new n ON n.sup = o.sup AND n.m = o.m WHERE o.v > coalesce(n.v, 0);
SELECT '';
SELECT '## Legacy incomes still pending at cutover (M4: no credit; land in the balance when approved)';
SELECT format('- %s incomes, amount %s', count(*), coalesce(sum("Amount"), 0)) FROM fin."FinancialTransactions"
WHERE "IsSponsorPayment" AND "SponsorshipId" IS NOT NULL AND "Status" IN (1, 2);
SELECT '';
SELECT '## Legacy rows unchanged (counts and checksums)';
SELECT format('- SponsorshipInstallments %s rows, md5 %s', count(*), md5(string_agg(i::text, '' ORDER BY i."Id"))) FROM fin."SponsorshipInstallments" i;
SELECT format('- SponsorshipAllocations %s rows, md5 %s', count(*), md5(string_agg(a::text, '' ORDER BY a."Id"))) FROM fin."SponsorshipAllocations" a;
