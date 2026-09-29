using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class F3LiveReversalIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_FinancialTransactions_ReversesTransactionId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.CreateIndex(
            name: "UX_FinancialTransactions_ReversesTransactionId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ReversesTransactionId",
            unique: true,
            filter: "\"ReversesTransactionId\" IS NOT NULL AND \"Status\" NOT IN (4, 5)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_FinancialTransactions_ReversesTransactionId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.CreateIndex(
            name: "UX_FinancialTransactions_ReversesTransactionId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "ReversesTransactionId",
            unique: true,
            filter: "\"ReversesTransactionId\" IS NOT NULL");
    }
}
