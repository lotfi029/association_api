using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INV3_K1_KitchenRef : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "KitchenLineId",
            schema: "inv",
            table: "StockDocuments",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockDocuments_KitchenLineId",
            schema: "inv",
            table: "StockDocuments",
            column: "KitchenLineId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_StockDocuments_KitchenLineId",
            schema: "inv",
            table: "StockDocuments");

        migrationBuilder.DropColumn(
            name: "KitchenLineId",
            schema: "inv",
            table: "StockDocuments");
    }
}
