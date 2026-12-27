using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261227112602_SharedAccounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE SEQUENCE fin.ftr_number_seq AS bigint START WITH 1 INCREMENT BY 1 NO CYCLE;");
        migrationBuilder.Sql("COMMENT ON SEQUENCE fin.ftr_number_seq IS 'Document numbers FTR_000001.. (transfers between funds)';");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_Amount",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_Shape",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_ToFund",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropIndex(
            name: "UX_FinancialAccounts_Main",
            schema: "fin",
            table: "FinancialAccounts");

        migrationBuilder.AddColumn<Guid>(
            name: "BelowZeroConfirmedBy",
            schema: "fin",
            table: "FinancialTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "PartOfTransactionId",
            schema: "fin",
            table: "FinancialTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "UX_FinancialTransactions_PartOfTransactionId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "PartOfTransactionId",
            unique: true,
            filter: "\"PartOfTransactionId\" IS NOT NULL AND \"Status\" NOT IN (4, 5)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_Amount",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "\"Amount\" <= 100000000 AND (\"Amount\" > 0 OR (\"Amount\" = 0 AND \"Type\" IN (1, 2, 3, 6) AND \"Status\" IN (1, 5)))");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_PartOf",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "\"PartOfTransactionId\" IS NULL OR (\"Type\" IN (5, 6) AND \"IsInterFund\" AND \"PartOfTransactionId\" <> \"Id\")");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_Shape",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "(\"Type\" IN (1, 2) AND \"FromAccountId\" IS NULL AND \"ToAccountId\" IS NULL AND ((\"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL) OR \"Status\" IN (1, 5))) OR (\"Type\" = 3 AND ((\"FromAccountId\" IS NOT NULL AND \"ToAccountId\" IS NOT NULL AND \"ToFundId\" IS NOT NULL) OR \"Status\" IN (1, 5)) AND (\"FromAccountId\" IS NULL OR \"ToAccountId\" IS NULL OR \"FromAccountId\" <> \"ToAccountId\") AND (\"ToAccountId\" IS NULL) = (\"ToFundId\" IS NULL) AND \"AccountId\" IS NULL AND \"CategoryId\" IS NULL) OR (\"Type\" = 4 AND \"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL AND \"AdjustmentSign\" IN (-1, 1)) OR (\"Type\" = 5 AND \"ReversesTransactionId\" IS NOT NULL) OR (\"Type\" = 6 AND (\"AccountId\" IS NOT NULL OR \"Status\" IN (1, 5)) AND \"FromAccountId\" IS NULL AND \"ToAccountId\" IS NULL AND \"CategoryId\" IS NULL AND \"ToFundId\" IS NOT NULL AND \"ToFundId\" <> \"FundId\" AND \"IsInterFund\")");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_ToFund",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "\"Type\" IN (3, 5, 6) OR (\"ToFundId\" IS NULL AND NOT \"IsInterFund\")");

        // One main box for the association (it was one per fund): the general fund's stays; when several are marked and the general
        // fund has none, none stays and the user picks.
        migrationBuilder.Sql("""
            UPDATE fin."FinancialAccounts" SET "IsMain" = false
            WHERE "IsMain"
              AND "FundId" NOT IN (SELECT "Id" FROM fin."Funds" WHERE "Kind" = 1 AND "IsSystem")
              AND (SELECT count(*) FROM fin."FinancialAccounts" WHERE "IsMain") > 1;
            """);

        // The three funds the association agreed on (spec 131), empty. Not added over a fund with the same code, or when an active
        // fund already serves that module.
        migrationBuilder.Sql("""
            INSERT INTO fin."Funds" ("Id", "Code", "NameAr", "Kind", "IsSystem", "Notes", "IsActive", "CreatedAtUtc", "AllowNegative", "ServesModule")
            SELECT gen_random_uuid(), n.code, n.name, 3, false, NULL, true, now(), false, n.module
            FROM (VALUES ('INV', 'صندوق المخزون', 1), ('AID', 'صندوق مساعدات الأسر', 3), ('SPO', 'صندوق الكفالات', 4)) AS n(code, name, module)
            WHERE NOT EXISTS (
                SELECT 1 FROM fin."Funds" f WHERE f."Code" = n.code OR f."NameAr" = n.name OR (f."IsActive" AND f."ServesModule" = n.module));
            """);

        migrationBuilder.CreateIndex(
            name: "UX_FinancialAccounts_Main",
            schema: "fin",
            table: "FinancialAccounts",
            column: "IsMain",
            unique: true,
            filter: "\"IsMain\"");

        migrationBuilder.AddForeignKey(
            name: "FK_FinancialTransactions_FinancialTransactions_PartOfTransacti~",
            schema: "fin",
            table: "FinancialTransactions",
            column: "PartOfTransactionId",
            principalSchema: "fin",
            principalTable: "FinancialTransactions",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <summary>Works only while no transfer between funds exists (the old shape refuses it). The three funds stay: a fund is never
    /// deleted, and Up adds nothing over them.</summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The main-box marks that Up cleared are not put back: which fund's box is main is picked again.
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS fin.ftr_number_seq;");

        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_FinancialTransactions_PartOfTransacti~",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropIndex(
            name: "UX_FinancialTransactions_PartOfTransactionId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_Amount",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_PartOf",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_Shape",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_ToFund",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropIndex(
            name: "UX_FinancialAccounts_Main",
            schema: "fin",
            table: "FinancialAccounts");

        migrationBuilder.DropColumn(
            name: "BelowZeroConfirmedBy",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "PartOfTransactionId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_Amount",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "\"Amount\" <= 100000000 AND (\"Amount\" > 0 OR (\"Amount\" = 0 AND \"Type\" IN (1, 2, 3) AND \"Status\" IN (1, 5)))");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_Shape",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "(\"Type\" IN (1, 2) AND \"FromAccountId\" IS NULL AND \"ToAccountId\" IS NULL AND ((\"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL) OR \"Status\" IN (1, 5))) OR (\"Type\" = 3 AND ((\"FromAccountId\" IS NOT NULL AND \"ToAccountId\" IS NOT NULL AND \"ToFundId\" IS NOT NULL) OR \"Status\" IN (1, 5)) AND (\"FromAccountId\" IS NULL OR \"ToAccountId\" IS NULL OR \"FromAccountId\" <> \"ToAccountId\") AND (\"ToAccountId\" IS NULL) = (\"ToFundId\" IS NULL) AND \"AccountId\" IS NULL AND \"CategoryId\" IS NULL) OR (\"Type\" = 4 AND \"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL AND \"AdjustmentSign\" IN (-1, 1)) OR (\"Type\" = 5 AND \"ReversesTransactionId\" IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_ToFund",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "\"Type\" IN (3, 5) OR (\"ToFundId\" IS NULL AND NOT \"IsInterFund\")");

        migrationBuilder.CreateIndex(
            name: "UX_FinancialAccounts_Main",
            schema: "fin",
            table: "FinancialAccounts",
            column: "FundId",
            unique: true,
            filter: "\"IsMain\"");
    }
}
