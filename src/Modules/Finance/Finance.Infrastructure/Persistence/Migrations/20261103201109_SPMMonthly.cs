using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SPMMonthly : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "EndMonth",
            schema: "fin",
            table: "Sponsorships",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<byte>(
            name: "Model",
            schema: "fin",
            table: "Sponsorships",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)1);

        migrationBuilder.AddColumn<decimal>(
            name: "MonthlyAmount",
            schema: "fin",
            table: "Sponsorships",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "NeedLineId",
            schema: "fin",
            table: "Sponsorships",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "StartMonth",
            schema: "fin",
            table: "Sponsorships",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsSponsorPayment",
            schema: "fin",
            table: "FinancialTransactions",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "SponsorMonthCredits",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                Month = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Source = table.Column<byte>(type: "smallint", nullable: false),
                TransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                FundId = table.Column<Guid>(type: "uuid", nullable: false),
                IsCancelled = table.Column<bool>(type: "boolean", nullable: false),
                CancelledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelledBy = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SponsorMonthCredits", x => x.Id);
                table.CheckConstraint("CK_SponsorMonthCredits_Amount", "\"Amount\" > 0");
                table.CheckConstraint("CK_SponsorMonthCredits_Month", "EXTRACT(DAY FROM \"Month\") = 1");
                table.CheckConstraint("CK_SponsorMonthCredits_Source", "\"Source\" IN (1, 2, 3) AND (\"Source\" <> 1 OR \"TransactionId\" IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_SponsorMonthCredits_FinancialTransactions_TransactionId",
                    column: x => x.TransactionId,
                    principalSchema: "fin",
                    principalTable: "FinancialTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SponsorMonthCredits_Funds_FundId",
                    column: x => x.FundId,
                    principalSchema: "fin",
                    principalTable: "Funds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SponsorshipAmounts",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                FromMonth = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SponsorshipAmounts", x => x.Id);
                table.CheckConstraint("CK_SponsorshipAmounts_Amount", "\"Amount\" > 0");
                table.CheckConstraint("CK_SponsorshipAmounts_Month", "EXTRACT(DAY FROM \"FromMonth\") = 1");
                table.ForeignKey(
                    name: "FK_SponsorshipAmounts_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "fin",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SponsorshipPauses",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorshipId = table.Column<Guid>(type: "uuid", nullable: false),
                FromMonth = table.Column<DateOnly>(type: "date", nullable: false),
                ToMonth = table.Column<DateOnly>(type: "date", nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SponsorshipPauses", x => x.Id);
                table.CheckConstraint("CK_SponsorshipPauses_Months", "EXTRACT(DAY FROM \"FromMonth\") = 1 AND (\"ToMonth\" IS NULL OR \"ToMonth\" >= \"FromMonth\")");
                table.ForeignKey(
                    name: "FK_SponsorshipPauses_Sponsorships_SponsorshipId",
                    column: x => x.SponsorshipId,
                    principalSchema: "fin",
                    principalTable: "Sponsorships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_Model",
            schema: "fin",
            table: "Sponsorships",
            column: "Model");

        migrationBuilder.CreateIndex(
            name: "IX_Sponsorships_NeedLineId",
            schema: "fin",
            table: "Sponsorships",
            column: "NeedLineId",
            filter: "\"NeedLineId\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Sponsorships_Model",
            schema: "fin",
            table: "Sponsorships",
            sql: "\"Model\" IN (1, 2)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Sponsorships_Monthly",
            schema: "fin",
            table: "Sponsorships",
            sql: "\"Model\" = 1 OR (\"MonthlyAmount\" > 0 AND \"StartMonth\" IS NOT NULL AND EXTRACT(DAY FROM \"StartMonth\") = 1 AND (\"EndMonth\" IS NULL OR EXTRACT(DAY FROM \"EndMonth\") = 1))");

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_SponsorPayments",
            schema: "fin",
            table: "FinancialTransactions",
            column: "SourceSupplierId",
            filter: "\"IsSponsorPayment\"");

        migrationBuilder.CreateIndex(
            name: "IX_SponsorMonthCredits_FundId",
            schema: "fin",
            table: "SponsorMonthCredits",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_SponsorMonthCredits_SupplierId_Month",
            schema: "fin",
            table: "SponsorMonthCredits",
            columns: new[] { "SupplierId", "Month" });

        migrationBuilder.CreateIndex(
            name: "IX_SponsorMonthCredits_TransactionId",
            schema: "fin",
            table: "SponsorMonthCredits",
            column: "TransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipAmounts_SponsorshipId_FromMonth",
            schema: "fin",
            table: "SponsorshipAmounts",
            columns: new[] { "SponsorshipId", "FromMonth" });

        migrationBuilder.CreateIndex(
            name: "IX_SponsorshipPauses_SponsorshipId",
            schema: "fin",
            table: "SponsorshipPauses",
            column: "SponsorshipId");

        // SPM (plan §5): a credit is insert-only except the cancel flag (false -> true, with who and when); never
        // deleted or truncated (the SponsorshipEvents trigger shape). ams_app loses DELETE (deploy/migrate/99-grants.sql).
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION fin.sponsor_month_credits_guard() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'UPDATE' THEN
                    IF OLD."IsCancelled" = false AND NEW."IsCancelled" = true
                       AND NEW."Id" = OLD."Id" AND NEW."SupplierId" = OLD."SupplierId" AND NEW."Month" = OLD."Month"
                       AND NEW."Amount" = OLD."Amount" AND NEW."Source" = OLD."Source"
                       AND NEW."TransactionId" IS NOT DISTINCT FROM OLD."TransactionId" AND NEW."FundId" = OLD."FundId"
                       AND NEW."CreatedBy" IS NOT DISTINCT FROM OLD."CreatedBy" AND NEW."CreatedAtUtc" = OLD."CreatedAtUtc" THEN
                        RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'fin.SponsorMonthCredits is insert-only except its cancel flag';
                END IF;
                RAISE EXCEPTION 'fin.SponsorMonthCredits is insert-only (% refused)', TG_OP;
            END $$;
            CREATE TRIGGER trg_sponsor_month_credits_guard BEFORE UPDATE OR DELETE ON fin."SponsorMonthCredits"
                FOR EACH ROW EXECUTE FUNCTION fin.sponsor_month_credits_guard();
            CREATE TRIGGER trg_sponsor_month_credits_no_truncate BEFORE TRUNCATE ON fin."SponsorMonthCredits"
                FOR EACH STATEMENT EXECUTE FUNCTION fin.sponsor_month_credits_guard();
            REVOKE DELETE ON fin."SponsorMonthCredits" FROM PUBLIC;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM fin."SponsorMonthCredits") OR EXISTS (SELECT 1 FROM fin."Sponsorships" WHERE "Model" = 2) THEN
                    RAISE EXCEPTION 'SPMMonthly Down refused: monthly-model rows exist - restore the pre-SPM dump instead';
                END IF;
            END $$;
            DROP TRIGGER IF EXISTS trg_sponsor_month_credits_guard ON fin."SponsorMonthCredits";
            DROP TRIGGER IF EXISTS trg_sponsor_month_credits_no_truncate ON fin."SponsorMonthCredits";
            DROP FUNCTION IF EXISTS fin.sponsor_month_credits_guard();
            """);

        migrationBuilder.DropTable(
            name: "SponsorMonthCredits",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorshipAmounts",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorshipPauses",
            schema: "fin");

        migrationBuilder.DropIndex(
            name: "IX_Sponsorships_Model",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropIndex(
            name: "IX_Sponsorships_NeedLineId",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Sponsorships_Model",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Sponsorships_Monthly",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_SponsorPayments",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "EndMonth",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropColumn(
            name: "Model",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropColumn(
            name: "MonthlyAmount",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropColumn(
            name: "NeedLineId",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropColumn(
            name: "StartMonth",
            schema: "fin",
            table: "Sponsorships");

        migrationBuilder.DropColumn(
            name: "IsSponsorPayment",
            schema: "fin",
            table: "FinancialTransactions");
    }
}
