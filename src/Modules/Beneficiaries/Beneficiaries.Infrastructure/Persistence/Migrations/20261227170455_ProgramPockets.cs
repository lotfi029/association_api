using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <summary>
/// association_docs#221: every program gets a pocket of its own. No money moves. A program alone on an ordinary fund keeps it, now
/// inside «صندوق الكفالات» and never below zero. A program on a shared, system or module fund gets a new, empty pocket, and what isn't posted yet
/// (its payments, its orders and their Finance drafts) goes there; what is posted stays where it posted. Undoing it frees the index only.
/// The funds are Finance's table: on a new database it isn't there yet, and there are no programs.
/// </summary>
public partial class _20261227170455_ProgramPockets : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(OwnPockets);

        migrationBuilder.DropIndex(
            name: "IX_Sponsorships_FundId",
            schema: "spn",
            table: "Sponsorships");

        migrationBuilder.CreateIndex(
            name: "UX_Sponsorships_FundId",
            schema: "spn",
            table: "Sponsorships",
            column: "FundId",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_Sponsorships_FundId",
            schema: "spn",
            table: "Sponsorships");

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_FundId",
            schema: "spn",
            table: "Sponsorships",
            column: "FundId");
    }

    private const string OwnPockets = """
        DO $$
        DECLARE
            parent uuid;
            program record;
            pocket uuid;
            free_code text;
            n int;
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM spn."Sponsorships")
               OR NOT EXISTS (SELECT 1 FROM information_schema.columns
                              WHERE table_schema = 'fin' AND table_name = 'Funds' AND column_name = 'ServesModule') THEN
                RETURN;
            END IF;

            SELECT f."Id" INTO parent FROM fin."Funds" f
            WHERE f."ParentFundId" IS NULL AND (f."ServesModule" = 4 OR f."Code" = 'SPO')
            ORDER BY COALESCE(f."ServesModule" = 4, false) DESC, f."IsActive" DESC, f."Id" LIMIT 1;
            IF parent IS NULL THEN
                parent := gen_random_uuid();
                INSERT INTO fin."Funds" ("Id", "Code", "NameAr", "Kind", "IsActive", "IsSystem", "AllowNegative", "CreatedAtUtc")
                VALUES (parent, 'SPO', 'صندوق الكفالات', 3, true, false, false, now());
            END IF;

            FOR program IN
                SELECT s."Id", s."Number", s."NameAr", s."Status", s."FundId",
                       (f."Id" IS NULL OR f."IsSystem" OR f."Kind" <> 3 OR f."ServesModule" IS NOT NULL OR f."Id" = parent
                        OR (SELECT count(*) FROM spn."Sponsorships" o WHERE o."FundId" = s."FundId") > 1) AS needs_own
                FROM spn."Sponsorships" s LEFT JOIN fin."Funds" f ON f."Id" = s."FundId"
                ORDER BY s."Number"
            LOOP
                IF NOT program.needs_own THEN
                    UPDATE fin."Funds" SET "ParentFundId" = parent, "AllowNegative" = false WHERE "Id" = program."FundId";
                    CONTINUE;
                END IF;

                free_code := upper(program."Number");
                n := 2;
                WHILE EXISTS (SELECT 1 FROM fin."Funds" WHERE "Code" = free_code) LOOP
                    free_code := upper(program."Number") || '-' || n;
                    n := n + 1;
                END LOOP;

                pocket := gen_random_uuid();
                INSERT INTO fin."Funds" ("Id", "Code", "NameAr", "Kind", "IsActive", "IsSystem", "AllowNegative", "ParentFundId", "CreatedAtUtc")
                VALUES (pocket, free_code, left(program."NameAr", 150), 3, program."Status" <> 4, false, false, parent, now());

                UPDATE spn."Payments" p SET "FundId" = pocket
                WHERE p."SponsorshipId" = program."Id" AND (p."Status" = 1 OR EXISTS (
                    SELECT 1 FROM fin."FinancialTransactions" t WHERE t."SourceSponsorshipDocumentId" = p."Id" AND t."Status" = 1));
                UPDATE spn."Orders" o SET "FundId" = pocket
                WHERE o."SponsorshipId" = program."Id" AND (o."Status" IN (1, 2) OR EXISTS (
                    SELECT 1 FROM fin."FinancialTransactions" t WHERE t."SourceSponsorshipDocumentId" = o."Id" AND t."Status" = 1));
                UPDATE fin."TransactionPartyLines" l SET "FundId" = pocket
                FROM fin."FinancialTransactions" t
                WHERE t."Id" = l."TransactionId" AND t."Status" = 1 AND t."SourceSponsorshipDocumentId" IN (
                    SELECT "Id" FROM spn."Payments" WHERE "SponsorshipId" = program."Id"
                    UNION ALL SELECT "Id" FROM spn."Orders" WHERE "SponsorshipId" = program."Id");
                UPDATE fin."FinancialTransactions" t SET "FundId" = pocket
                WHERE t."Status" = 1 AND t."SourceSponsorshipDocumentId" IN (
                    SELECT "Id" FROM spn."Payments" WHERE "SponsorshipId" = program."Id"
                    UNION ALL SELECT "Id" FROM spn."Orders" WHERE "SponsorshipId" = program."Id");
                UPDATE spn."Sponsorships" SET "FundId" = pocket WHERE "Id" = program."Id";
            END LOOP;
        END $$;
        """;
}
