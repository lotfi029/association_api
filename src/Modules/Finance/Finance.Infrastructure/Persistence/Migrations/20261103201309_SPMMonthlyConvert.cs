using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// SPM (plan §7, owner revisions M2/M4/M5): converts every Month×N / Year×N sponsorship to the monthly model, in one
/// transaction that CHECKS ITSELF before it ends.
/// <list type="bullet">
/// <item>Monthly amount = Amount ÷ N (Month×N) or Amount ÷ 12N (Year×N), 2 decimals. Day/Week rows (and a rounded amount of
/// 0) stay Model 1 (listed by <c>scripts/spm/report.sql</c>).</item>
/// <item>Start month = month of StartDate; end month = the earliest of month(EndDate), month(cancelled) and
/// month(completed) (Cairo); Suspended → an open pause from month(SuspendedFrom).</item>
/// <item>Every income of a converted sponsorship gets <c>IsSponsorPayment = true</c> (new column only; M4: one still
/// pending at cutover has no credit and lands in the balance when approved).</item>
/// <item>Each live allocation to an installment of an approved, unreversed payment becomes a Payment credit in the
/// installment's due month, CAPPED at that sponsor-month's required in payment order (M5); the excess stays in the
/// balance (no credit row).</item>
/// <item>M2: per sponsor, old collected (Σ approved, unreversed incomes of his converted sponsorships) must equal
/// Σ credits + balance (Σ sponsor payments − Σ credits), every balance must be ≥ 0, and every marked payment's source must
/// be its sponsorship's sponsor - otherwise RAISE EXCEPTION (counts only, no names) and nothing is converted.</item>
/// </list>
/// Legacy installments and allocations are never touched (read-only history); only new tables and new columns are
/// written. Validated on seed data only - run <c>scripts/spm/dry-run.sh</c> on a production copy before deploying.
/// </summary>
public partial class SPMMonthlyConvert : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
            DO $spm$
            DECLARE
                v_mismatch int;
                v_negative int;
                v_source int;
            BEGIN
                CREATE TEMP TABLE spm_conv ON COMMIT DROP AS
                SELECT s."Id", s."SponsorSupplierId" AS sup, s."Status" AS status,
                       CASE s."IntervalUnit" WHEN 3 THEN round(s."Amount" / s."IntervalCount", 2)
                                             WHEN 4 THEN round(s."Amount" / (12 * s."IntervalCount"), 2) END AS monthly,
                       date_trunc('month', s."StartDate")::date AS start_m,
                       (SELECT min(x) FROM (VALUES
                            (date_trunc('month', s."EndDate")::date),
                            (CASE WHEN s."Status" = 5 THEN date_trunc('month', (s."CancelledAtUtc" AT TIME ZONE 'UTC') AT TIME ZONE 'Africa/Cairo')::date END),
                            (CASE WHEN s."Status" = 4 THEN date_trunc('month', (s."CompletedAtUtc" AT TIME ZONE 'UTC') AT TIME ZONE 'Africa/Cairo')::date END)
                        ) v(x)) AS end_m,
                       CASE WHEN s."Status" = 3 THEN date_trunc('month', coalesce(s."SuspendedFrom", s."StartDate"))::date END AS pause_m
                FROM fin."Sponsorships" s
                WHERE s."Model" = 1 AND s."IntervalUnit" IN (3, 4);
                DELETE FROM spm_conv WHERE monthly IS NULL OR monthly <= 0;

                UPDATE fin."Sponsorships" s
                SET "Model" = 2, "MonthlyAmount" = c.monthly, "StartMonth" = c.start_m, "EndMonth" = c.end_m
                FROM spm_conv c WHERE c."Id" = s."Id";

                INSERT INTO fin."SponsorshipAmounts" ("Id", "SponsorshipId", "FromMonth", "Amount", "CreatedBy", "CreatedAtUtc")
                SELECT gen_random_uuid(), c."Id", c.start_m, c.monthly, '00000000-0000-0000-0000-000000000000', now() AT TIME ZONE 'UTC'
                FROM spm_conv c;

                INSERT INTO fin."SponsorshipPauses" ("Id", "SponsorshipId", "FromMonth", "ToMonth", "CreatedBy", "CreatedAtUtc")
                SELECT gen_random_uuid(), c."Id", greatest(c.pause_m, c.start_m), NULL, '00000000-0000-0000-0000-000000000000', now() AT TIME ZONE 'UTC'
                FROM spm_conv c WHERE c.pause_m IS NOT NULL;

                UPDATE fin."FinancialTransactions" t SET "IsSponsorPayment" = true
                FROM spm_conv c WHERE t."SponsorshipId" = c."Id" AND t."Type" = 1;

                SELECT count(*) INTO v_source FROM fin."FinancialTransactions" t JOIN spm_conv c ON c."Id" = t."SponsorshipId"
                WHERE t."IsSponsorPayment" AND t."SourceSupplierId" IS DISTINCT FROM c.sup;
                IF v_source > 0 THEN
                    RAISE EXCEPTION 'SPMMonthlyConvert: % sponsorship incomes whose source is not their sponsor - nothing converted', v_source;
                END IF;

                -- the counted legacy payments: approved, with no approved reversal
                CREATE TEMP TABLE spm_paid ON COMMIT DROP AS
                SELECT t."Id", t."SponsorshipId", c.sup, t."Amount", t."Date", t."FundId"
                FROM fin."FinancialTransactions" t JOIN spm_conv c ON c."Id" = t."SponsorshipId"
                WHERE t."Type" = 1 AND t."Status" = 3
                  AND NOT EXISTS (SELECT 1 FROM fin."FinancialTransactions" r WHERE r."ReversesTransactionId" = t."Id" AND r."Status" = 3);

                CREATE TEMP TABLE spm_raw ON COMMIT DROP AS
                SELECT p.sup, date_trunc('month', i."DueDate")::date AS m, p."Id" AS tx, p."FundId" AS fund, p."Date" AS tdate,
                       sum(a."Amount") AS amt
                FROM fin."SponsorshipAllocations" a
                JOIN fin."SponsorshipInstallments" i ON i."Id" = a."InstallmentId"
                JOIN spm_paid p ON p."Id" = a."TransactionId"
                WHERE NOT a."IsReversed"
                GROUP BY p.sup, date_trunc('month', i."DueDate")::date, p."Id", p."FundId", p."Date";

                CREATE TEMP TABLE spm_req ON COMMIT DROP AS
                SELECT r.sup, r.m, coalesce(sum(c.monthly), 0) AS req
                FROM (SELECT DISTINCT sup, m FROM spm_raw) r
                LEFT JOIN spm_conv c ON c.sup = r.sup AND c.start_m <= r.m AND (c.end_m IS NULL OR r.m <= c.end_m)
                     AND (c.pause_m IS NULL OR r.m < greatest(c.pause_m, c.start_m)) AND c.status <> 1
                GROUP BY r.sup, r.m;

                INSERT INTO fin."SponsorMonthCredits"
                    ("Id", "SupplierId", "Month", "Amount", "Source", "TransactionId", "FundId", "IsCancelled", "CreatedBy", "CreatedAtUtc")
                SELECT gen_random_uuid(), o.sup, o.m, o.credit, 1, o.tx, o.fund, false, NULL, now() AT TIME ZONE 'UTC'
                FROM (
                    SELECT r.sup, r.m, r.tx, r.fund,
                           least(r.amt, greatest(q.req - (sum(r.amt) OVER (PARTITION BY r.sup, r.m ORDER BY r.tdate, r.tx ROWS UNBOUNDED PRECEDING) - r.amt), 0)) AS credit
                    FROM spm_raw r JOIN spm_req q ON q.sup = r.sup AND q.m = r.m
                ) o
                WHERE o.credit > 0;

                -- M2: the self-check (counts only)
                WITH old AS (SELECT sup, sum("Amount") AS v FROM spm_paid GROUP BY sup),
                     cr AS (SELECT k."SupplierId" AS sup, sum(k."Amount") AS v FROM fin."SponsorMonthCredits" k
                            JOIN spm_paid p ON p."Id" = k."TransactionId" WHERE NOT k."IsCancelled" GROUP BY k."SupplierId"),
                     pay AS (SELECT t."SourceSupplierId" AS sup, sum(t."Amount") AS v FROM fin."FinancialTransactions" t
                             WHERE t."IsSponsorPayment" AND t."Type" = 1 AND t."Status" = 3
                               AND NOT EXISTS (SELECT 1 FROM fin."FinancialTransactions" r WHERE r."ReversesTransactionId" = t."Id" AND r."Status" = 3)
                             GROUP BY t."SourceSupplierId")
                SELECT count(*) FILTER (WHERE coalesce(o.v, 0) <> coalesce(c.v, 0) + (coalesce(p.v, 0) - coalesce(c.v, 0))
                                          OR coalesce(o.v, 0) <> coalesce(p.v, 0)),
                       count(*) FILTER (WHERE coalesce(p.v, 0) - coalesce(c.v, 0) < 0)
                INTO v_mismatch, v_negative
                FROM (SELECT DISTINCT sup FROM spm_conv) s
                LEFT JOIN old o ON o.sup = s.sup LEFT JOIN cr c ON c.sup = s.sup LEFT JOIN pay p ON p.sup = s.sup;

                IF v_mismatch > 0 OR v_negative > 0 THEN
                    RAISE EXCEPTION 'SPMMonthlyConvert: % sponsors differ, % negative balances - nothing converted', v_mismatch, v_negative;
                END IF;

                RAISE NOTICE 'SPMMonthlyConvert: % sponsorships converted, difference 0', (SELECT count(*) FROM spm_conv);
            END
            $spm$;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
            DO $$ BEGIN
                RAISE EXCEPTION 'SPMMonthlyConvert Down refused: restore the pre-SPM dump';
            END $$;
            """);
}
