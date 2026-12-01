using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KD3KitchenApprovedPurchaseOrder : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "KitchenApprovedAtUtc",
            schema: "inv",
            table: "PurchaseOrders",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "KitchenApprovedByEmployeeId",
            schema: "inv",
            table: "PurchaseOrders",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "KitchenApprovedAtUtc",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.DropColumn(
            name: "KitchenApprovedByEmployeeId",
            schema: "inv",
            table: "PurchaseOrders");
    }
}
