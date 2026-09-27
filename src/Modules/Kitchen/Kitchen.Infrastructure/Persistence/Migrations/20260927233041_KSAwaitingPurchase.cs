using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KSAwaitingPurchase : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "Origin",
            schema: "kit",
            table: "ProductionPlans",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)1);

        migrationBuilder.AddColumn<Guid>(
            name: "PurchaseOrderId",
            schema: "kit",
            table: "ProductionPlans",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "PurchaseOrderId",
            schema: "kit",
            table: "ProductionOrders",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionPlans_PurchaseOrderId",
            schema: "kit",
            table: "ProductionPlans",
            column: "PurchaseOrderId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrders_PurchaseOrderId",
            schema: "kit",
            table: "ProductionOrders",
            column: "PurchaseOrderId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ProductionPlans_PurchaseOrderId",
            schema: "kit",
            table: "ProductionPlans");

        migrationBuilder.DropIndex(
            name: "IX_ProductionOrders_PurchaseOrderId",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropColumn(
            name: "Origin",
            schema: "kit",
            table: "ProductionPlans");

        migrationBuilder.DropColumn(
            name: "PurchaseOrderId",
            schema: "kit",
            table: "ProductionPlans");

        migrationBuilder.DropColumn(
            name: "PurchaseOrderId",
            schema: "kit",
            table: "ProductionOrders");
    }
}
