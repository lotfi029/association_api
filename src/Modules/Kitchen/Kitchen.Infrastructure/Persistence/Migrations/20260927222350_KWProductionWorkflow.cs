using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KWProductionWorkflow : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrders_MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders",
            column: "MaterialRequestId");

        migrationBuilder.AddForeignKey(
            name: "FK_ProductionOrders_MaterialRequests_MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders",
            column: "MaterialRequestId",
            principalSchema: "kit",
            principalTable: "MaterialRequests",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ProductionOrders_MaterialRequests_MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropIndex(
            name: "IX_ProductionOrders_MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropColumn(
            name: "MaterialRequestId",
            schema: "kit",
            table: "ProductionOrders");
    }
}
