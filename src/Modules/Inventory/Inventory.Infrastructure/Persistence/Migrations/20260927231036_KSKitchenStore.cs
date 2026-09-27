using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KSKitchenStore : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "KitchenId",
            schema: "inv",
            table: "Warehouses",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Warehouses_KitchenId",
            schema: "inv",
            table: "Warehouses",
            column: "KitchenId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Warehouses_KitchenId",
            schema: "inv",
            table: "Warehouses");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "inv",
            table: "Warehouses");
    }
}
