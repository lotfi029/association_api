using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>
/// «الخزينة الرئيسية»: the cash box a fund's collections start on, at most one per fund, always an active cash box. A fund with
/// exactly one active cash box gets it marked here; a fund with several keeps none until somebody chooses.
/// </summary>
public partial class _20261227060231_MainCashBox : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsMain",
            schema: "fin",
            table: "FinancialAccounts",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateIndex(
            name: "UX_FinancialAccounts_Main",
            schema: "fin",
            table: "FinancialAccounts",
            column: "FundId",
            unique: true,
            filter: "\"IsMain\"");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialAccounts_Main",
            schema: "fin",
            table: "FinancialAccounts",
            sql: "NOT \"IsMain\" OR (\"Type\" = 1 AND \"IsActive\")");

        migrationBuilder.Sql("""
            UPDATE fin."FinancialAccounts" a SET "IsMain" = TRUE
            WHERE a."Type" = 1 AND a."IsActive"
              AND NOT EXISTS (SELECT 1 FROM fin."FinancialAccounts" o
                  WHERE o."FundId" = a."FundId" AND o."Type" = 1 AND o."IsActive" AND o."Id" <> a."Id");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_FinancialAccounts_Main",
            schema: "fin",
            table: "FinancialAccounts");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialAccounts_Main",
            schema: "fin",
            table: "FinancialAccounts");

        migrationBuilder.DropColumn(
            name: "IsMain",
            schema: "fin",
            table: "FinancialAccounts");
    }
}
