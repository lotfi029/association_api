using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KV2K6Supply : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_MaterialRequestLines_Qty",
            schema: "kit",
            table: "MaterialRequestLines");

        migrationBuilder.DropCheckConstraint(
            name: "CK_LineMaterialMovements_Kind",
            schema: "kit",
            table: "LineMaterialMovements");

        migrationBuilder.AddColumn<Guid>(
            name: "PurchaseOrderId",
            schema: "kit",
            table: "MaterialRequests",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "RequestedDeliveryDate",
            schema: "kit",
            table: "MaterialRequests",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "PurchaseQty",
            schema: "kit",
            table: "MaterialRequestLines",
            type: "numeric(18,3)",
            precision: 18,
            scale: 3,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "PurchaseReceivedQty",
            schema: "kit",
            table: "MaterialRequestLines",
            type: "numeric(18,3)",
            precision: 18,
            scale: 3,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_PurchaseOrderId",
            schema: "kit",
            table: "MaterialRequests",
            column: "PurchaseOrderId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MaterialRequestLines_Qty",
            schema: "kit",
            table: "MaterialRequestLines",
            sql: "\"RequestedQty\" >= 0 AND \"PurchaseQty\" >= 0 AND \"RequestedQty\" + \"PurchaseQty\" > 0 AND \"ReceivedQty\" >= 0 AND \"PurchaseReceivedQty\" >= 0");

        migrationBuilder.AddCheckConstraint(
            name: "CK_LineMaterialMovements_Kind",
            schema: "kit",
            table: "LineMaterialMovements",
            sql: "\"Kind\" BETWEEN 1 AND 7");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_PurchaseOrderId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropCheckConstraint(
            name: "CK_MaterialRequestLines_Qty",
            schema: "kit",
            table: "MaterialRequestLines");

        migrationBuilder.DropCheckConstraint(
            name: "CK_LineMaterialMovements_Kind",
            schema: "kit",
            table: "LineMaterialMovements");

        migrationBuilder.DropColumn(
            name: "PurchaseOrderId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropColumn(
            name: "RequestedDeliveryDate",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropColumn(
            name: "PurchaseQty",
            schema: "kit",
            table: "MaterialRequestLines");

        migrationBuilder.DropColumn(
            name: "PurchaseReceivedQty",
            schema: "kit",
            table: "MaterialRequestLines");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MaterialRequestLines_Qty",
            schema: "kit",
            table: "MaterialRequestLines",
            sql: "\"RequestedQty\" > 0 AND \"ReceivedQty\" >= 0");

        migrationBuilder.AddCheckConstraint(
            name: "CK_LineMaterialMovements_Kind",
            schema: "kit",
            table: "LineMaterialMovements",
            sql: "\"Kind\" BETWEEN 1 AND 6");
    }
}
