using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SESeasonIds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "inv",
            table: "StockReceipts",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SeasonId",
            schema: "inv",
            table: "PurchaseOrders",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockReceipts_SeasonId",
            schema: "inv",
            table: "StockReceipts",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_SeasonId",
            schema: "inv",
            table: "PurchaseOrders",
            column: "SeasonId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_StockReceipts_SeasonId",
            schema: "inv",
            table: "StockReceipts");

        migrationBuilder.DropIndex(
            name: "IX_PurchaseOrders_SeasonId",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "inv",
            table: "StockReceipts");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "inv",
            table: "PurchaseOrders");
    }
}
