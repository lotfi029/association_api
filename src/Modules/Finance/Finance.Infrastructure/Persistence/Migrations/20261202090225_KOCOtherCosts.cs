using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KOCOtherCosts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "SourceKitchenCostId",
            schema: "fin",
            table: "FinancialTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_SourceKitchenCostId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "SourceKitchenCostId",
            filter: "\"SourceKitchenCostId\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_SourceKitchenCostId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "SourceKitchenCostId",
            schema: "fin",
            table: "FinancialTransactions");
    }
}
