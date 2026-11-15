using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INV3_K6_PoDeliveryDate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<DateOnly>(
            name: "RequestedDeliveryDate",
            schema: "inv",
            table: "PurchaseOrders",
            type: "date",
            nullable: true);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(
            name: "RequestedDeliveryDate",
            schema: "inv",
            table: "PurchaseOrders");
}
