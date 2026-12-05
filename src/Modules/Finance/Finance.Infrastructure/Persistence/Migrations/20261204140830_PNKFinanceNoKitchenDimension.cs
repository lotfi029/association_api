using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>PNK D14: Finance without the kitchen and season dimension. Unmap, never drop (BR-007): the KitchenId / SeasonId
/// columns of FinancialTransactions and KitchenId of MoneyLedger stay in the database with their historic values (all
/// nullable, no longer written). Only the kitchen CHECK and its index go.</summary>
public partial class PNKFinanceNoKitchenDimension : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_KitchenId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FinancialTransactions_Kitchen",
            schema: "fin",
            table: "FinancialTransactions");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_KitchenId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "KitchenId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FinancialTransactions_Kitchen",
            schema: "fin",
            table: "FinancialTransactions",
            sql: "(\"KitchenId\" IS NULL AND \"SeasonId\" IS NULL) OR \"FundKind\" = 2");
    }
}
