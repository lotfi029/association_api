using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SpnRemoveOldSponsorships : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_ProgramOrderLines_ProgramOrderLineId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_Programs_ProgramId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_Sponsorships_SponsorshipId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropTable(
            name: "EnrollmentShares",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramEvents",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramGoodsContributions",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramOrderCharges",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorMonthCredits",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorSettings",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorshipAllocations",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorshipAmounts",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorshipEvents",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorshipPauses",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramOrderLines",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramSponsors",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SponsorshipInstallments",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramOrders",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "SupportEntries",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramEnrollments",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "ProgramItems",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "Sponsorships",
            schema: "fin");

        migrationBuilder.DropTable(
            name: "Programs",
            schema: "fin");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_ProgramId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_ProgramOrderLineId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_SponsorPayments",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_SponsorshipId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_OneLink",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_ProgramLine",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "IsSponsorPayment",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "ProgramId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "ProgramOrderLineId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "SponsorshipId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_OneLink",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "num_nonnulls(\"LoanId\", \"SettlesEntryId\") <= 1");

        // check-ledgers: dropped fin."SponsorshipEvents"
        // check-ledgers: dropped fin."ProgramEvents"
        // check-ledgers: dropped fin."SponsorMonthCredits"
        // SPN: the old sponsorships and programs leave with their sequences, trigger functions and settings rows. The
        // money documents they recorded stay as plain income / expense (their ledger rows are untouched).
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS fin.spn_number_seq; DROP SEQUENCE IF EXISTS fin.prg_number_seq; DROP SEQUENCE IF EXISTS fin.pgo_number_seq;");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS fin.sponsorship_events_immutable(); DROP FUNCTION IF EXISTS fin.sponsor_month_credits_guard(); DROP FUNCTION IF EXISTS fin.program_events_immutable();");
        migrationBuilder.Sql("DELETE FROM fin.\"Settings\" WHERE \"Key\" IN ('Finance.SponsorshipGraceDays', 'Finance.Sponsorships.MonthSwitchDay');");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // One-way: the dropped tables held the old sponsorship data. Roll back by restoring the pre-SPN dump.
        _ = migrationBuilder;
        throw new NotSupportedException("SpnRemoveOldSponsorships is one-way - restore the pre-SPN pg_dump.");
    }
}
