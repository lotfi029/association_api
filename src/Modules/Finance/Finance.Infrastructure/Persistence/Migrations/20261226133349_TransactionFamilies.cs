using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// The families of a sponsorship order's expense, stored on their own (until now only beside the sponsor charges, in
/// <c>fin.TransactionPartyLines</c>, which are left as they are). Insert-only: row + TRUNCATE trigger and REVOKE. The backfill
/// reads <c>spn."OrderLines"</c> - Beneficiaries' scripts run before Finance's (scripts/cloud-common.sh) - and fills only order
/// documents that have no row, whatever their status, so running it again adds nothing. It is the function
/// <c>fin.fill_transaction_families</c>, which also runs at every start (<c>TransactionFamilyFill</c>). It changes no money and no
/// party row. What it can't fill is counted here in a WARNING (deploy/migrate/run.sh shows warnings, not notices).
/// </summary>
public partial class _20261226133349_TransactionFamilies : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TransactionFamilies",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                OrderLineId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TransactionFamilies", x => x.Id);
                table.CheckConstraint("CK_TransactionFamilies_Amount", "\"Amount\" > 0");
                table.ForeignKey(
                    name: "FK_TransactionFamilies_FinancialTransactions_TransactionId",
                    column: x => x.TransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_TransactionFamilies_FamilyId_TransactionId",
            schema: "fin",
            table: "TransactionFamilies",
            columns: new[] { "FamilyId", "TransactionId" });

        migrationBuilder.CreateIndex(
            name: "IX_TransactionFamilies_TransactionId",
            schema: "fin",
            table: "TransactionFamilies",
            column: "TransactionId");

        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.transaction_families_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION '% is insert-only', TG_TABLE_NAME;
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_transaction_families_immutable
            BEFORE UPDATE OR DELETE ON fin."TransactionFamilies"
            FOR EACH ROW EXECUTE FUNCTION fin.transaction_families_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_transaction_families_no_truncate
            BEFORE TRUNCATE ON fin."TransactionFamilies"
            FOR EACH STATEMENT EXECUTE FUNCTION fin.transaction_families_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON fin.\"TransactionFamilies\" FROM PUBLIC;");

        // The rows SponsorshipMoney.RecordAsync writes: one per live family line with an amount (Type 2 = Expense). Returns how many
        // it added. It is a function because it also runs at every start (TransactionFamilyFill): the old API still serves while this
        // migration runs, and after a rollback, and may record one more order. The advisory lock makes two runs at once wait for each
        // other: a row added twice could never be removed.
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION fin.fill_transaction_families() RETURNS integer AS $$
            DECLARE
                added integer;
            BEGIN
                IF to_regclass('spn."OrderLines"') IS NULL THEN
                    RETURN 0;
                END IF;

                PERFORM pg_advisory_xact_lock(hashtextextended('fin.fill_transaction_families', 0));

                INSERT INTO fin."TransactionFamilies" ("Id", "TransactionId", "FamilyId", "Amount", "OrderLineId")
                SELECT gen_random_uuid(), t."Id", l."FamilyId", l."Amount", l."Id"
                FROM fin."FinancialTransactions" t
                JOIN spn."OrderLines" l ON l."OrderId" = t."SourceSponsorshipDocumentId"
                WHERE t."Type" = 2 AND l."IsLiveLine" AND l."FamilyId" IS NOT NULL AND l."Amount" > 0
                  AND NOT EXISTS (SELECT 1 FROM fin."TransactionFamilies" f WHERE f."TransactionId" = t."Id");

                GET DIAGNOSTICS added = ROW_COUNT;
                RETURN added;
            END;
            $$ LANGUAGE plpgsql;
            """);

        // Status 3 = Approved. An order that pays only sponsors names no family, so it is not counted as missing.
        migrationBuilder.Sql(
            """
            DO $backfill$
            DECLARE
                missing integer;
            BEGIN
                PERFORM fin.fill_transaction_families();
                IF to_regclass('spn."OrderLines"') IS NULL THEN
                    RETURN;
                END IF;

                SELECT count(*) INTO missing
                FROM fin."FinancialTransactions" t
                WHERE t."Type" = 2 AND t."Status" = 3 AND t."SourceSponsorshipDocumentId" IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM fin."TransactionFamilies" f WHERE f."TransactionId" = t."Id")
                  AND NOT EXISTS (
                    SELECT 1 FROM spn."OrderLines" l
                    WHERE l."OrderId" = t."SourceSponsorshipDocumentId" AND l."IsLiveLine" AND l."RecipientSupplierId" IS NOT NULL);
                IF missing > 0 THEN
                    RAISE WARNING 'TransactionFamilies: % posted order document(s) could not be given their families', missing;
                END IF;
            END
            $backfill$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "TransactionFamilies",
            schema: "fin");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.fill_transaction_families();");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.transaction_families_immutable();");
    }
}
